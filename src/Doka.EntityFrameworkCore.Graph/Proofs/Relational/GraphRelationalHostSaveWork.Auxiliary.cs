namespace Doka.EntityFrameworkCore.Graph;

internal sealed partial class GraphRelationalHostSaveWork
{
    private async ValueTask CaptureAuxiliaryParentAsync(
        Effect effect,
        SourceEffect source,
        bool original,
        CancellationToken token
    )
    {
        GraphRelationalMutationRow? parent;

        if (original && source.Before is { } before)
        {
            parent = await StructuralParentAsync(effect.View.Store, before, token)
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
                    GraphRelationalProjection.Compose(owner, components),
                    token)
                .ConfigureAwait(false);

            parent = selected is null
                ? null
                : GraphSourceScope.IsAuxiliary(selected.Source.Kind)
                    ? await StructuralParentAsync(effect.View.Store, selected, token)
                        .ConfigureAwait(false)
                    : await GraphRelationalMutationExecutor
                        .ReloadOptionalAsync(effect.View.Store, selected, token)
                        .ConfigureAwait(false);
        }

        if (parent is not null)
        {
            var captured = await RetainAuxiliaryParentAsync(effect.View, parent, token)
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
        CancellationToken token
    )
    {
        try
        {
            for (var index = 0; index < view.AuxiliaryParents.Count; index++)
            {
                var existing = view.AuxiliaryParents[index];

                if (await GraphRelationalMutationRows
                    .SamePhysicalAsync(view.Store, existing.Before, parent, token)
                    .ConfigureAwait(false))
                {
                    parent.Dispose();

                    return existing;
                }
            }

            await GraphRelationalMutationRows
                .CaptureKeysAsync(view.Store, parent, token)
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

    private async ValueTask MarkAuxiliaryParentsAsync(
        Effect effect,
        SourceEffect source,
        CancellationToken token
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
                for (var parentIndex = 0; parentIndex < source.AuxiliaryParents.Count; parentIndex++)
                {
                    source.AuxiliaryParents[parentIndex].Changed = true;
                }

                continue;
            }

            using var actual = await StructuralParentAsync(store, child, token)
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

            for (var selected = 0; selected < effect.View.AuxiliaryParents.Count; selected++)
            {
                var candidate = effect.View.AuxiliaryParents[selected];

                if (await GraphRelationalMutationRows
                    .SamePhysicalAsync(store, candidate.Before, actual, token)
                    .ConfigureAwait(false))
                {
                    candidate.Changed = true;
                    found = true;

                    break;
                }
            }

            if (!found
                && !await HasStructuralEffectAsync(effect.View, actual, token)
                    .ConfigureAwait(false))
            {
                throw Invalid("An auxiliary Host write reached an owner outside its captured lifetime envelope.");
            }
        }
    }

    private async ValueTask FinishAuxiliaryParentsAsync(
        CancellationToken token
    )
    {
        for (var viewIndex = 0; viewIndex < _views.Count; viewIndex++)
        {
            var view = _views[viewIndex];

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
                        token)
                    .ConfigureAwait(false);

                if (after is null
                    || await HasStructuralEffectAsync(view, after, token)
                        .ConfigureAwait(false))
                {
                    continue;
                }

                await view
                    .Store
                    .FinishDerivedStateAsync(parent.Before, after, token)
                    .ConfigureAwait(false);
            }
        }
    }

    private async ValueTask<bool> HasStructuralEffectAsync(
        View view,
        GraphRelationalMutationRow row,
        CancellationToken token
    )
    {
        for (var index = 0; index < _effects.Count; index++)
        {
            var effect = _effects[index];

            if (!ReferenceEquals(effect.View, view))
            {
                continue;
            }

            for (var sourceIndex = 0; sourceIndex < effect.Sources.Count; sourceIndex++)
            {
                var source = effect.Sources[sourceIndex];

                if (source.After is { } actual
                    && !GraphSourceScope.IsAuxiliary(actual.Source.Kind)
                    && (effect.Changed || source.Before is null)
                    && await GraphRelationalMutationRows
                        .SamePhysicalAsync(view.Store, actual, row, token)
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
        CancellationToken token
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
                    .ReadKeyAsync(current, role, token)
                    .ConfigureAwait(false);

                var next = await FindParentAsync(store, parent, key, token)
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
        object key,
        CancellationToken token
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
                    token)
                .ConfigureAwait(false);
        }

        GraphRelationalMutationRow? result = null;

        try
        {
            await foreach (var row in store
                .ReadRowsAsync(
                    parent,
                    store.GraphKey,
                    GraphRelationalCanonicalIdentity.ParentKey(parent),
                    key,
                    null,
                    token,
                    maximumRows: 2)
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
