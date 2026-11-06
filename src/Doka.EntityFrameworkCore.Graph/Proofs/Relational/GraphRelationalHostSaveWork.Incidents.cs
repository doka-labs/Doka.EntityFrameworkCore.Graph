namespace Doka.EntityFrameworkCore.Graph;

internal sealed partial class GraphRelationalHostSaveWork
{
    private async ValueTask CaptureIncidentSourcesAsync(
        View view,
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

            for (var selected = 0; selected < effect.Sources.Count; selected++)
            {
                var source = effect.Sources[selected];
                var impact = GraphHostAdjacencyTransition.Impact(
                    effect.Entry,
                    new GraphHostAdjacencyBinding(
                        view.Store.Binding.Descriptor,
                        source.Source,
                        source.Aliases));

                source.Incident = impact is GraphHostAdjacencyImpact.Incident or GraphHostAdjacencyImpact.NodeBirth;
                view.HasIncidentTransitions |= source.Incident;
            }
        }

        if (!view.HasIncidentTransitions)
        {
            return;
        }

        await IndexTrackedOriginalsAsync(view, after: false, token)
            .ConfigureAwait(false);

        for (var index = 0; index < _effects.Count; index++)
        {
            var effect = _effects[index];

            if (!ReferenceEquals(effect.View, view))
            {
                continue;
            }

            for (var selected = 0; selected < effect.Sources.Count; selected++)
            {
                var source = effect.Sources[selected];

                if (source.Incident
                    && source.Before is { } before)
                {
                    await CaptureIncidentNodeAsync(view, before, token)
                        .ConfigureAwait(false);
                }
            }
        }
    }

    private async ValueTask CaptureIncidentNodeAsync(
        View view,
        GraphRelationalMutationRow node,
        CancellationToken token
    )
    {
        var store = view.Store;
        var canonical = await store
            .ReadKeyAsync(node, node.Source.Key!, token)
            .ConfigureAwait(false);

        var sources = store.Binding.Descriptor.Sources;

        for (var index = 0; index < sources.Count; index++)
        {
            var source = sources[index];

            if (source.Kind is not GraphSourceKind.Edge)
            {
                continue;
            }

            for (var endpoint = 0; endpoint < 2; endpoint++)
            {
                var key = endpoint == 0
                    ? source.SourceKey!
                    : source.TargetKey!;

                var predicates = await store
                    .BindKeyAsync(source, key, canonical, token)
                    .ConfigureAwait(false);

                if (predicates is null)
                {
                    continue;
                }

                // WHY: A node transition can affect untracked originals, but unrelated components
                // cannot depend on that node. Native endpoint predicates bound the impact to its degree.
                await foreach (var row in store
                    .ReadScanRowsAsync(source, store.GraphKey, predicates, token)
                    .ConfigureAwait(false))
                {
                    await RetainIncidentAsync(view, row, token)
                        .ConfigureAwait(false);
                }
            }
        }
    }

    private async ValueTask RetainIncidentAsync(
        View view,
        GraphRelationalMutationRow row,
        CancellationToken token
    )
    {
        var retained = false;

        try
        {
            var identities = await IncidentIdentitiesAsync(view, row.Source, token)
                .ConfigureAwait(false);

            if (!await identities
                .Before
                .AddAsync(row, token)
                .ConfigureAwait(false))
            {
                return;
            }

            SourceEffect? tracked = null;
            var trackedSet = TrackedOriginals(view, row.Source);

            if (trackedSet?.Before is { } trackedBefore
                && await trackedBefore
                    .FindOrdinalAsync(row, token)
                    .ConfigureAwait(false) is { } ordinal)
            {
                if ((ulong)ordinal >= (ulong)trackedSet.BeforeOwners.Count)
                {
                    throw Invalid("A tracked native identity returned an unknown capture ordinal.");
                }

                tracked = trackedSet.BeforeOwners[(int)ordinal];
            }

            await GraphRelationalMutationRows
                .CaptureKeysAsync(view.Store, row, token)
                .ConfigureAwait(false);

            if (tracked is null)
            {
                var locator = new Dictionary<IProperty, object?>();

                foreach (var property in GraphRelationalSourceQuery.Locator(row.Source))
                {
                    locator.Add(property, row.Value(property));
                }

                // WHY: An untracked incident can be changed by a native Host FK cascade.
                // Journal its addressed physical owner before effects, without copying any
                // unrelated source population into the rollback reference relation.
                using var physical = await view
                        .Store
                        .ReadPhysicalRowAsync(row.Source.Metadata, locator, token)
                        .ConfigureAwait(false)
                    ?? throw Invalid("A captured incident lost its physical before owner.");
            }

            var reference = _executor.CapturesHostDirect
                ? await GraphRelationalHostEdgeEffects
                    .For(view.Store.Binding.Descriptor)
                    .CaptureAsync(view.Store, row, token)
                    .ConfigureAwait(false)
                : null;

            Reserve(1);
            view.IncidentOriginals.Add(new IncidentOriginal(row, tracked, reference));
            retained = true;
        }
        finally
        {
            if (!retained)
            {
                row.Dispose();
            }
        }
    }

    private async ValueTask PrepareAffectedSourcesAsync(
        View view,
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

            for (var source = 0; source < effect.Sources.Count; source++)
            {
                if (effect.Sources[source].Before is { } before)
                {
                    await GraphRelationalAdjacencyState
                        .PrepareAsync(
                            view.Store,
                            before,
                            token,
                            effect.Entry.State is EntityState.Deleted)
                        .ConfigureAwait(false);
                }
            }
        }

        for (var index = 0; index < view.IncidentOriginals.Count; index++)
        {
            var incident = view.IncidentOriginals[index];

            if (incident.Tracked is null)
            {
                await GraphRelationalAdjacencyState
                    .PrepareAsync(view.Store, incident.Before, token)
                    .ConfigureAwait(false);
            }
        }
    }

    private static async ValueTask WithdrawIncidentSourcesAsync(
        View view,
        CancellationToken token
    )
    {
        for (var index = 0; index < view.IncidentOriginals.Count; index++)
        {
            var incident = view.IncidentOriginals[index];
            await GraphRelationalAdjacencyState
                .WithdrawPreparedAsync(view.Store, incident.Before, token)
                .ConfigureAwait(false);

            if (incident.Tracked is { } tracked)
            {
                tracked.AdjacencyWithdrawn = true;
            }
        }
    }

    private async ValueTask FinishIncidentSourcesAsync(
        View view,
        CancellationToken token
    )
    {
        for (var index = 0; index < view.IncidentOriginals.Count; index++)
        {
            var incident = view.IncidentOriginals[index];

            if (incident.Tracked is not null)
            {
                continue;
            }

            using var after = await GraphRelationalMutationExecutor
                .ReloadOptionalAsync(
                    view.Store,
                    incident.Before,
                    token)
                .ConfigureAwait(false);

            if (after is null
                || await GraphRelationalMutationRows
                    .HasChangedAsync(
                        view.Store,
                        incident.Before,
                        after,
                        token)
                    .ConfigureAwait(false))
            {
                await view
                    .Store
                    .FinishDerivedStateAsync(incident.Before, after, token)
                    .ConfigureAwait(false);

                view.Changed = true;
            }

            if (after is not null)
            {
                await GraphRelationalAdjacencyState
                    .PublishPreparedOriginalAsync(view.Store, after, token)
                    .ConfigureAwait(false);
            }

            if (_executor.CapturesHostDirect)
            {
                await GraphRelationalHostEdgeEffects
                    .For(view.Store.Binding.Descriptor)
                    .PublishAsync(
                        _executor,
                        view.Store,
                        incident.BeforeReference,
                        incident.Before,
                        after,
                        token)
                    .ConfigureAwait(false);
            }
        }

        await PublishNewIncidentSourcesAsync(view, token)
            .ConfigureAwait(false);
    }

    private async ValueTask PublishNewIncidentSourcesAsync(
        View view,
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

            for (var selected = 0; selected < effect.Sources.Count; selected++)
            {
                var source = effect.Sources[selected];

                if (!source.Incident
                    || source.After is not { } node)
                {
                    continue;
                }

                var store = view.Store;
                var canonical = await store
                    .ReadKeyAsync(node, node.Source.Key!, token)
                    .ConfigureAwait(false);

                for (var edgeIndex = 0; edgeIndex < store.Binding.Descriptor.Sources.Count; edgeIndex++)
                {
                    var edge = store.Binding.Descriptor.Sources[edgeIndex];

                    if (edge.Kind is not GraphSourceKind.Edge)
                    {
                        continue;
                    }

                    for (var endpoint = 0; endpoint < 2; endpoint++)
                    {
                        var key = endpoint == 0
                            ? edge.SourceKey!
                            : edge.TargetKey!;

                        var predicates = await store
                            .BindKeyAsync(edge, key, canonical, token)
                            .ConfigureAwait(false);

                        if (predicates is null)
                        {
                            continue;
                        }

                        await foreach (var after in store
                            .ReadScanRowsAsync(edge, store.GraphKey, predicates, token)
                            .ConfigureAwait(false))
                        {
                            using (after)
                            {
                                if (await WasCapturedIncidentAsync(view, after, token)
                                        .ConfigureAwait(false)
                                    || await IsTrackedAfterAsync(view, after, token)
                                        .ConfigureAwait(false))
                                {
                                    continue;
                                }

                                var identities = await IncidentIdentitiesAsync(view, after.Source, token)
                                    .ConfigureAwait(false);

                                if (!await identities
                                    .After
                                    .AddAsync(after, token)
                                    .ConfigureAwait(false))
                                {
                                    continue;
                                }

                                await store
                                    .FinishDerivedStateAsync(null, after, token)
                                    .ConfigureAwait(false);

                                view.Changed = true;

                                if (_executor.CapturesHostDirect)
                                {
                                    await GraphRelationalHostEdgeEffects
                                        .For(store.Binding.Descriptor)
                                        .PublishAsync(_executor, store, null, null, after, token)
                                        .ConfigureAwait(false);
                                }
                            }
                        }
                    }
                }
            }
        }
    }

    private async ValueTask IndexTrackedOriginalsAsync(
        View view,
        bool after,
        CancellationToken token
    )
    {
        if (!view.HasIncidentTransitions)
        {
            return;
        }

        for (var index = 0; index < _effects.Count; index++)
        {
            var effect = _effects[index];

            if (!ReferenceEquals(effect.View, view))
            {
                continue;
            }

            for (var selected = 0; selected < effect.Sources.Count; selected++)
            {
                var source = effect.Sources[selected];
                var row = after
                    ? source.After
                    : source.Before;

                if (row?.Source.Kind is not GraphSourceKind.Edge)
                {
                    continue;
                }

                var tracked = TrackedOriginals(view, row.Source);

                if (tracked is null)
                {
                    Reserve(1);
                    tracked = new TrackedOriginalSet(row.Source);
                    view.TrackedOriginals.Add(tracked);
                }

                var physical = after
                    ? tracked.After
                    : tracked.Before;

                if (physical is null)
                {
                    physical = await GraphRelationalHostPhysicalSet
                        .CreateAsync(view.Store, row.Source, token)
                        .ConfigureAwait(false);

                    if (after)
                    {
                        tracked.After = physical;
                    }
                    else
                    {
                        tracked.Before = physical;
                    }
                }

                if (await physical
                        .AddAsync(row, token)
                        .ConfigureAwait(false)
                    && !after)
                {
                    Reserve(1);
                    tracked.BeforeOwners.Add(source);
                }
            }
        }
    }

    private static TrackedOriginalSet? TrackedOriginals(
        View view,
        GraphSourceDescriptor source
    )
    {
        for (var index = 0; index < view.TrackedOriginals.Count; index++)
        {
            if (ReferenceEquals(view.TrackedOriginals[index].Source, source))
            {
                return view.TrackedOriginals[index];
            }
        }

        return null;
    }

    private static async ValueTask<bool> IsTrackedAfterAsync(
        View view,
        GraphRelationalMutationRow after,
        CancellationToken token
    )
    {
        var tracked = TrackedOriginals(view, after.Source);

        return tracked?.After is { } physical
            && await physical
                .ContainsAsync(after, token)
                .ConfigureAwait(false);
    }

    private async ValueTask<bool> WasCapturedIncidentAsync(
        View view,
        GraphRelationalMutationRow after,
        CancellationToken token
    )
    {
        var identities = await IncidentIdentitiesAsync(view, after.Source, token)
            .ConfigureAwait(false);

        return await identities
            .Before
            .ContainsAsync(after, token)
            .ConfigureAwait(false);
    }

    private async ValueTask<IncidentIdentities> IncidentIdentitiesAsync(
        View view,
        GraphSourceDescriptor source,
        CancellationToken token
    )
    {
        for (var index = 0; index < view.IncidentSets.Count; index++)
        {
            if (ReferenceEquals(view.IncidentSets[index].Before.Source, source))
            {
                return view.IncidentSets[index];
            }
        }

        var before = await GraphRelationalHostPhysicalSet
            .CreateAsync(view.Store, source, token)
            .ConfigureAwait(false);

        GraphRelationalHostPhysicalSet? after = null;

        try
        {
            after = await GraphRelationalHostPhysicalSet
                .CreateAsync(view.Store, source, token)
                .ConfigureAwait(false);

            var result = new IncidentIdentities(before, after);
            Reserve(1);
            view.IncidentSets.Add(result);

            return result;
        }
        catch (Exception primary)
        {
            var failure = await GraphReadCleanup
                .CaptureAsync(after, primary)
                .ConfigureAwait(false);

            failure = await GraphReadCleanup
                .CaptureAsync(before, failure)
                .ConfigureAwait(false);

            GraphReadCleanup.Throw(failure);

            throw;
        }
    }

    private sealed class TrackedOriginalSet
    {
        public TrackedOriginalSet(
            GraphSourceDescriptor source
        )
        {
            Source = source;
            BeforeOwners = [];
        }

        internal GraphSourceDescriptor Source { get; }
        internal GraphRelationalHostPhysicalSet? Before { get; set; }
        internal GraphRelationalHostPhysicalSet? After { get; set; }
        internal List<SourceEffect> BeforeOwners { get; }
    }

    private sealed record IncidentIdentities(
        GraphRelationalHostPhysicalSet Before,
        GraphRelationalHostPhysicalSet After
    );

    private sealed record IncidentOriginal(
        GraphRelationalMutationRow Before,
        SourceEffect? Tracked,
        object? BeforeReference
    );
}
