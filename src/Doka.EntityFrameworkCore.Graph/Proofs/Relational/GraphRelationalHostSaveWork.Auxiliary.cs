namespace Doka.EntityFrameworkCore.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal sealed partial class GraphRelationalHostSaveWork
{
    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    private async Task CaptureAuxiliaryParentAsync(
        Effect effect,
        SourceEffect source,
        bool original,
        CancellationToken cancellationToken
    )
    {
        GraphRelationalMutationRow? parent;

        if (original && source.Before is { } before)
        {
            parent = await StructuralParentAsync(effect.View.Store, before, cancellationToken)
                .ConfigureAwait(false);
        }
        else
        {
            var owner = GraphSourceScope.OwnerRole(source.Source)
                .KeyBinding!;

            var components = new object?[owner.Components.Count];

            for (var index = 0; index < components.Length; index++)
            {
                var component = owner.Components[index];

                if (component.Property is not { } property)
                {
                    components[index] = component.Literal!.Value;

                    continue;
                }

                var actual = source.Aliases[property.Metadata];

                if (effect.Entry.IsUnknown(actual))
                {
                    // WHY: A newly generated principal has no old lifetime to capture. The actual
                    // tracked structural insertion must account for it after EF resolves the output.
                    return;
                }

                var value = effect.Entry.Value(actual, original);
                var provider = actual
                        .GetRelationalTypeMapping()
                        .Converter
                        ?.ConvertToProvider(value)
                    ?? value;

                components[index] = property
                        .Metadata
                        .GetRelationalTypeMapping()
                        .Converter
                        ?.ConvertFromProvider(provider)
                    ?? provider;
            }

            var immediate = GraphSourceScope
                .Resolve(effect.View.Store.Binding.Descriptor, source.Source)[1];

            using var selected = await FindParentAsync(
                    effect.View.Store,
                    immediate,
                    GraphSourceKey.FromTracked(
                        owner.CanonicalType,
                        GraphRelationalProjection.Compose(owner, components)),
                    cancellationToken)
                .ConfigureAwait(false);

            parent = true switch
            {
                _ when selected is null => null,
                _ when GraphSourceScope.IsAuxiliary(selected.Source.Kind) => await StructuralParentAsync(
                        effect.View.Store,
                        selected,
                        cancellationToken)
                    .ConfigureAwait(false),
                _ => await GraphRelationalMutationExecutor
                    .ReloadOptionalAsync(effect.View.Store, selected, cancellationToken)
                    .ConfigureAwait(false),
            };
        }

        if (parent is not null)
        {
            var captured = await RetainAuxiliaryParentAsync(effect.View, parent, cancellationToken)
                .ConfigureAwait(false);

            if (!source.AuxiliaryParents.Contains(captured))
            {
                Reserve(1);
                source.AuxiliaryParents.Add(captured);
            }
        }
    }

    private async ValueTask<AuxiliaryParent> RetainAuxiliaryParentAsync(
        View view,
        GraphRelationalMutationRow parent,
        CancellationToken cancellationToken
    )
    {
        try
        {
            // WHY: Keep ordered index access to resolve the first retained parent with the same physical identity.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < view.AuxiliaryParents.Count; index++)
            {
                var existing = view.AuxiliaryParents[index];

                if (await GraphRelationalMutationRows
                    .SamePhysicalAsync(view.Store, existing.Before, parent, cancellationToken)
                    .ConfigureAwait(false))
                {
                    parent.Dispose();

                    return existing;
                }
            }

            await GraphRelationalMutationRows
                .CaptureKeysAsync(view.Store, parent, cancellationToken)
                .ConfigureAwait(false);

            Reserve(1);
            var captured = new AuxiliaryParent(parent);
            view.AuxiliaryParents.Add(captured);

            return captured;
        }
        catch
        {
            parent.Dispose();

            throw;
        }
    }

    private async Task MarkAuxiliaryParentsAsync(
        Effect effect,
        SourceEffect source,
        CancellationToken cancellationToken
    )
    {
        var store = effect.View.Store;
        for (var index = 0; index < 2; index++)
        {
            var child = index == 0
                ? source.Before
                : source.After;

            if (child is null)
            {
                continue;
            }

            // WHY: A deleted child cannot be queried for its owner after EF. The complete finite
            // before-owner set was captured while every original owner and its joins still existed.
            if (index == 0)
            {
                // WHY: Keep ordered index access to mark matching auxiliary parents in their retained order.
                // ReSharper disable once ForCanBeConvertedToForeach
                for (var parentIndex = 0; parentIndex < source.AuxiliaryParents.Count; parentIndex++)
                {
                    source.AuxiliaryParents[parentIndex].Changed = true;
                }

                continue;
            }

            using var actual = await StructuralParentAsync(store, child, cancellationToken)
                .ConfigureAwait(false);

            if (actual is null)
            {
                throw Invalid("A selected auxiliary after-image has no actual structural owner.");
            }

            if (IsNonlocalSource(effect.View, actual.Source))
            {
                // WHY: The earlier complete native OLD/current source pass already maintained
                // this actual parent, including new participation caused by the same dependency.
                continue;
            }

            var found = false;

            // WHY: Keep ordered index access to mark matching auxiliary parents in their retained order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var selected = 0; selected < effect.View.AuxiliaryParents.Count; selected++)
            {
                var candidate = effect.View.AuxiliaryParents[selected];

                if (await GraphRelationalMutationRows
                    .SamePhysicalAsync(store, candidate.Before, actual, cancellationToken)
                    .ConfigureAwait(false))
                {
                    candidate.Changed = true;
                    found = true;

                    break;
                }
            }

            if (!found
                && !await HasStructuralEffectAsync(effect.View, actual, cancellationToken)
                    .ConfigureAwait(false))
            {
                throw Invalid("An auxiliary Host write reached an owner outside its captured lifetime envelope.");
            }
        }
    }

    private async Task FinishAuxiliaryParentsAsync(
        CancellationToken cancellationToken
    )
    {
        // WHY: Keep ordered index access to finish changed auxiliary parents in their retained view order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var viewIndex = 0; viewIndex < _views.Count; viewIndex++)
        {
            var view = _views[viewIndex];

            // WHY: Keep ordered index access to finish changed auxiliary parents in their retained view order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < view.AuxiliaryParents.Count; index++)
            {
                var parent = view.AuxiliaryParents[index];

                if (!parent.Changed
                    || IsNonlocalSource(view, parent.Before.Source))
                {
                    continue;
                }

                using var after = await GraphRelationalMutationExecutor
                    .ReloadOptionalAsync(
                        view.Store,
                        parent.Before,
                        cancellationToken)
                    .ConfigureAwait(false);

                if (after is null
                    || await HasStructuralEffectAsync(view, after, cancellationToken)
                        .ConfigureAwait(false))
                {
                    continue;
                }

                await view
                    .Store
                    .FinishDerivedStateAsync(parent.Before, after, cancellationToken)
                    .ConfigureAwait(false);
            }
        }
    }

    private async ValueTask<bool> HasStructuralEffectAsync(
        View view,
        GraphRelationalMutationRow row,
        CancellationToken cancellationToken
    )
    {
        // WHY: Keep ordered index access to inspect retained effects and sources in their captured order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < _effects.Count; index++)
        {
            var effect = _effects[index];

            if (!ReferenceEquals(effect.View, view))
            {
                continue;
            }

            // WHY: Keep ordered index access to inspect retained effects and sources in their captured order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var sourceIndex = 0; sourceIndex < effect.Sources.Count; sourceIndex++)
            {
                var source = effect.Sources[sourceIndex];

                if (source.After is { } actual
                    && !GraphSourceScope.IsAuxiliary(actual.Source.Kind)
                    && (effect.Changed || source.Before is null)
                    && await GraphRelationalMutationRows
                        .SamePhysicalAsync(view.Store, actual, row, cancellationToken)
                        .ConfigureAwait(false))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static async ValueTask<GraphRelationalMutationRow?> StructuralParentAsync(
        GraphRelationalMutationStore store,
        GraphRelationalMutationRow child,
        CancellationToken cancellationToken
    )
    {
        var current = child;
        GraphRelationalMutationRow? owned = null;

        try
        {
            while (GraphSourceScope.IsAuxiliary(current.Source.Kind))
            {
                var parent = GraphSourceScope
                    .Resolve(store.Binding.Descriptor, current.Source)[1];

                var role = GraphSourceScope.OwnerRole(current.Source)
                    .KeyBinding!;

                var key = await store
                    .ReadKeyAsync(current, role, cancellationToken)
                    .ConfigureAwait(false);

                var next = await FindParentAsync(store, parent, key, cancellationToken)
                    .ConfigureAwait(false);

                owned?.Dispose();
                owned = next ?? throw Invalid("A selected auxiliary row has no participating structural owner.");
                current = owned;
            }

            var result = owned;
            owned = null;

            return result;
        }
        finally
        {
            owned?.Dispose();
        }
    }

    private static async ValueTask<GraphRelationalMutationRow?> FindParentAsync(
        GraphRelationalMutationStore store,
        GraphSourceDescriptor parent,
        GraphSourceKey key,
        CancellationToken cancellationToken
    )
    {
        if (parent.Kind is GraphSourceKind.Edge or GraphSourceKind.Node or GraphSourceKind.HostNode)
        {
            return await GraphRelationalMutationRows
                .FindAsync(
                    store,
                    store.GraphKey,
                    parent.Kind is GraphSourceKind.HostNode
                        ? GraphSourceKind.Node
                        : parent.Kind,
                    key,
                    cancellationToken)
                .ConfigureAwait(false);
        }

        GraphRelationalMutationRow? result = null;

        try
        {
            await foreach (var row in store
                .ReadRowsAsync(
                    parent,
                    GraphRelationalCanonicalIdentity.ParentKey(parent),
                    key,
                    null,
                    cancellationToken,
                    maximumRows: 2)

                // WHY: ReadRowsAsync already receives the same token;
                // keep the enumeration cancellation contract explicit.
                // ReSharper disable once RedundantWithCancellation
                .WithCancellation(cancellationToken)
                .ConfigureAwait(false))
            {
                if (result is not null)
                {
                    row.Dispose();

                    throw Invalid("A selected auxiliary row has an ambiguous actual owner.");
                }

                result = row;
            }

            return result;
        }
        catch
        {
            result?.Dispose();

            throw;
        }
    }

    private sealed class AuxiliaryParent
    {
        public AuxiliaryParent(
            GraphRelationalMutationRow before
        )
        {
            Before = before;
        }

        internal GraphRelationalMutationRow Before { get; }
        internal bool Changed { get; set; }
    }
}
