namespace Doka.EntityFrameworkCore.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal sealed partial class GraphRelationalHostSaveWork
{
    private async Task CaptureNonlocalSourcesAsync(
        View view,
        CancellationToken cancellationToken
    )
    {
        var sources = NonlocalSources(view);

        foreach (var source in sources)
        {
            Reserve(1);
            var before = await GraphRelationalHostSourceBefore
                .CaptureAsync(view.Store, source, cancellationToken)
                .ConfigureAwait(false);

            view.BeforeSources.Add(before);

            // WHY: Keep ordered index access to capture nonlocal source images in their retained effect order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var effectIndex = 0; effectIndex < _effects.Count; effectIndex++)
            {
                var effect = _effects[effectIndex];

                if (!ReferenceEquals(effect.View, view))
                {
                    continue;
                }

                // WHY: Keep ordered index access to capture nonlocal source images in their retained effect order.
                // ReSharper disable once ForCanBeConvertedToForeach
                for (var selected = 0; selected < effect.Sources.Count; selected++)
                {
                    var tracked = effect.Sources[selected];

                    if (ReferenceEquals(tracked.Source, source)
                        && tracked.Before is { } original)
                    {
                        // WHY: The tracked owner retains its genuine pre-delete proof producer.
                        // A restored OLD row must not manufacture or duplicate that authority.
                        await before
                            .MarkHandledAsync(original, cancellationToken)
                            .ConfigureAwait(false);
                    }
                }
            }
        }
    }

    private GraphSourceDescriptor[] NonlocalSources(
        View view
    )
    {
        var definition = view.Store.Binding.Descriptor;
        var selected = new HashSet<GraphSourceDescriptor>(ReferenceEqualityComparer.Instance);

        // WHY: Keep ordered index access to select nonlocal dependency sources in their existing indexed order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < _effects.Count; index++)
        {
            var effect = _effects[index];

            if (!ReferenceEquals(effect.View, view))
            {
                continue;
            }

            var domains = Domains(effect.Entry);

            // WHY: Keep ordered index access to select nonlocal dependency sources in their existing indexed order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var domainIndex = 0; domainIndex < domains.Count; domainIndex++)
            {
                var domain = domains[domainIndex];

                if (domain.Binding.Source is not null
                    || !ReferenceEquals(domain.Binding.Definition, definition))
                {
                    continue;
                }

                var paths = domain.Binding.Proof.SourcePaths;

                // WHY: Keep ordered index access to select nonlocal dependency sources in their existing indexed order.
                // ReSharper disable once ForCanBeConvertedToForeach
                for (var path = 0; path < paths.Count; path++)
                {
                    var source = definition.Sources.Single(candidate => candidate.Path == paths[path]);
                    selected.Add(
                        GraphSourceScope.IsAuxiliary(source.Kind)
                            ? GraphSourceScope
                                .Resolve(definition, source)[^1]
                            : source);
                }
            }
        }

        if (selected.Any(source => source.Kind is GraphSourceKind.Node or GraphSourceKind.HostNode))
        {
            // WHY: Node participation/canonical coordinates are endpoint dependencies even when
            // an unchanged original stores only a local principal FK or direct endpoint values.
            // WHY: Keep ordered index access to select nonlocal dependency sources in their existing indexed order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < definition.Sources.Count; index++)
            {
                if (definition.Sources[index].Kind is GraphSourceKind.Edge)
                {
                    selected.Add(definition.Sources[index]);
                }
            }
        }

        return definition
            .Sources
            .Where(source => selected.Contains(source)
                && source.Kind is GraphSourceKind.Node or GraphSourceKind.HostNode or GraphSourceKind.Edge)

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray();
    }

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    private async Task FinishNonlocalSourcesAsync(
        View view,
        int order,
        CancellationToken cancellationToken
    )
    {
        // WHY: Keep ordered index access to finish captured nonlocal sources in their retained order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < view.BeforeSources.Count; index++)
        {
            var captured = view.BeforeSources[index];
            var priority = captured.Source.Kind is GraphSourceKind.Edge
                ? 2
                : 1;

            if (order != priority)
            {
                continue;
            }

            var store = view.Store;

            await foreach (var before in captured
                .ReadAsync(cancellationToken)

                // WHY: ReadAsync already receives the same token;
                // keep the enumeration cancellation contract explicit.
                // ReSharper disable once RedundantWithCancellation
                .WithCancellation(cancellationToken)
                .ConfigureAwait(false))
            {
                using (before)
                using (var after = await GraphRelationalMutationExecutor
                    .ReloadOptionalAsync(store, before, cancellationToken)
                    .ConfigureAwait(false))
                {
                    if (after is not null
                        && !await GraphRelationalMutationRows
                            .HasChangedAsync(
                                store,
                                before,
                                after,
                                cancellationToken)
                            .ConfigureAwait(false)
                        && !await AuxiliaryChangedAsync(view, after, cancellationToken)
                            .ConfigureAwait(false))
                    {
                        // WHY: A declared dependency may change a joined duration/cost expression
                        // while local row/key values survive. Validate its actual final feature values.
                        await GraphRelationalConfiguredValues
                            .ValidateOwnerAsync(store, after, cancellationToken)
                            .ConfigureAwait(false);

                        continue;
                    }

                    GraphRelationalHostEdgeEffects.Reference? previous = null;

                    if (_executor.CapturesHostDirect
                        && before.Source.Kind is GraphSourceKind.Edge)
                    {
                        previous = await GraphRelationalHostEdgeEffects
                            .For(store.Binding.Descriptor)
                            .CaptureAsync(store, before, cancellationToken)
                            .ConfigureAwait(false);
                    }

                    await store
                        .FinishDerivedStateAsync(before, after, cancellationToken)
                        .ConfigureAwait(false);

                    view.Changed = true;

                    if (_executor.CapturesHostDirect
                        && before.Source.Kind is GraphSourceKind.Edge)
                    {
                        await GraphRelationalHostEdgeEffects
                            .For(store.Binding.Descriptor)
                            .PublishAsync(
                                _executor,
                                store,
                                previous,
                                before,
                                after,
                                cancellationToken)
                            .ConfigureAwait(false);
                    }
                }
            }

            await foreach (var after in store
                .ReadScanRowsAsync(captured.Source, null, cancellationToken)

                // WHY: ReadScanRowsAsync already receives the same token;
                // keep the enumeration cancellation contract explicit.
                // ReSharper disable once RedundantWithCancellation
                .WithCancellation(cancellationToken)
                .ConfigureAwait(false))
            {
                using (after)
                {
                    if (await captured
                            .ContainsAsync(after, cancellationToken)
                            .ConfigureAwait(false)
                        || await HasStructuralEffectAsync(view, after, cancellationToken)
                            .ConfigureAwait(false))
                    {
                        continue;
                    }

                    await store
                        .FinishDerivedStateAsync(null, after, cancellationToken)
                        .ConfigureAwait(false);

                    view.Changed = true;

                    if (_executor.CapturesHostDirect
                        && after.Source.Kind is GraphSourceKind.Edge)
                    {
                        await GraphRelationalHostEdgeEffects
                            .For(store.Binding.Descriptor)
                            .PublishAsync(
                                _executor,
                                store,
                                null,
                                null,
                                after,
                                cancellationToken)
                            .ConfigureAwait(false);
                    }
                }
            }
        }
    }

    private static bool IsNonlocalSource(
        View view,
        GraphSourceDescriptor source
    )
    {
        // WHY: Keep ordered index access to find the exact retained source before deciding nonlocal coverage.
        // ReSharper disable once ForCanBeConvertedToForeach
        // ReSharper disable once LoopCanBeConvertedToQuery
        for (var index = 0; index < view.BeforeSources.Count; index++)
        {
            if (ReferenceEquals(view.BeforeSources[index].Source, source))
            {
                return true;
            }
        }

        return false;
    }

    private static async ValueTask<bool> AuxiliaryChangedAsync(
        View view,
        GraphRelationalMutationRow after,
        CancellationToken cancellationToken
    )
    {
        // WHY: Keep ordered index access to stop at the first changed retained auxiliary parent.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < view.AuxiliaryParents.Count; index++)
        {
            var parent = view.AuxiliaryParents[index];

            if (parent.Changed
                && await GraphRelationalMutationRows
                    .SamePhysicalAsync(
                        view.Store,
                        parent.Before,
                        after,
                        cancellationToken)
                    .ConfigureAwait(false))
            {
                return true;
            }
        }

        return false;
    }
}
