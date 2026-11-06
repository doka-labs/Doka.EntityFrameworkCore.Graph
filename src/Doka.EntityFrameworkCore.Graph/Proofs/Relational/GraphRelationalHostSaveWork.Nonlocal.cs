namespace Doka.EntityFrameworkCore.Graph;

internal sealed partial class GraphRelationalHostSaveWork
{
    private async ValueTask CaptureNonlocalSourcesAsync(
        View view,
        CancellationToken token
    )
    {
        var sources = NonlocalSources(view);

        for (var index = 0; index < sources.Length; index++)
        {
            var source = sources[index];
            Reserve(1);
            var before = await GraphRelationalHostSourceBefore
                .CaptureAsync(view.Store, source, token)
                .ConfigureAwait(false);

            view.BeforeSources.Add(before);

            for (var effectIndex = 0; effectIndex < _effects.Count; effectIndex++)
            {
                var effect = _effects[effectIndex];

                if (!ReferenceEquals(effect.View, view))
                {
                    continue;
                }

                for (var selected = 0; selected < effect.Sources.Count; selected++)
                {
                    var tracked = effect.Sources[selected];

                    if (ReferenceEquals(tracked.Source, source)
                        && tracked.Before is { } original)
                    {
                        // WHY: The tracked owner retains its genuine pre-delete proof producer.
                        // A restored OLD row must not manufacture or duplicate that authority.
                        await before
                            .MarkHandledAsync(original, token)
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

        for (var index = 0; index < _effects.Count; index++)
        {
            var effect = _effects[index];

            if (!ReferenceEquals(effect.View, view))
            {
                continue;
            }

            var domains = Domains(effect.Entry);

            for (var domainIndex = 0; domainIndex < domains.Count; domainIndex++)
            {
                var domain = domains[domainIndex];

                if (domain.Binding.Source is not null
                    || !ReferenceEquals(domain.Binding.Definition, definition))
                {
                    continue;
                }

                var paths = domain.Binding.Proof.SourcePaths;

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
            .ToArray();
    }

    private async ValueTask FinishNonlocalSourcesAsync(
        View view,
        int order,
        CancellationToken token
    )
    {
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
                .ReadAsync(token)
                .ConfigureAwait(false))
            {
                using (before)
                using (var after = await GraphRelationalMutationExecutor
                    .ReloadOptionalAsync(store, before, token)
                    .ConfigureAwait(false))
                {
                    if (after is not null
                        && !await GraphRelationalMutationRows
                            .HasChangedAsync(
                                store,
                                before,
                                after,
                                token)
                            .ConfigureAwait(false)
                        && !await AuxiliaryChangedAsync(view, after, token)
                            .ConfigureAwait(false))
                    {
                        // WHY: A declared dependency may change a joined duration/cost expression
                        // while local row/key values survive. Validate its actual final feature values.
                        await GraphRelationalConfiguredValues
                            .ValidateOwnerAsync(store, after, token)
                            .ConfigureAwait(false);

                        continue;
                    }

                    object? previous = null;

                    if (_executor.CapturesHostDirect
                        && before.Source.Kind is GraphSourceKind.Edge)
                    {
                        previous = await GraphRelationalHostEdgeEffects
                            .For(store.Binding.Descriptor)
                            .CaptureAsync(store, before, token)
                            .ConfigureAwait(false);
                    }

                    await store
                        .FinishDerivedStateAsync(before, after, token)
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
                                token)
                            .ConfigureAwait(false);
                    }
                }
            }

            await foreach (var after in store
                .ReadScanRowsAsync(captured.Source, store.GraphKey, null, token)
                .ConfigureAwait(false))
            {
                using (after)
                {
                    if (await captured
                            .ContainsAsync(after, token)
                            .ConfigureAwait(false)
                        || await HasStructuralEffectAsync(view, after, token)
                            .ConfigureAwait(false))
                    {
                        continue;
                    }

                    await store
                        .FinishDerivedStateAsync(null, after, token)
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
                                token)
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
        CancellationToken token
    )
    {
        for (var index = 0; index < view.AuxiliaryParents.Count; index++)
        {
            var parent = view.AuxiliaryParents[index];

            if (parent.Changed
                && await GraphRelationalMutationRows
                    .SamePhysicalAsync(
                        view.Store,
                        parent.Before,
                        after,
                        token)
                    .ConfigureAwait(false))
            {
                return true;
            }
        }

        return false;
    }
}
