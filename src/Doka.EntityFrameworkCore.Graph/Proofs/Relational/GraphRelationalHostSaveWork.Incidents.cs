namespace Doka.EntityFrameworkCore.Graph;

internal sealed partial class GraphRelationalHostSaveWork
{
    private async ValueTask CaptureIncidentSourcesAsync(
        View view,
        CancellationToken cancellationToken
    )
    {
        // WHY: Keep ordered index access to capture incident sources in their retained effect order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < _effects.Count; index++)
        {
            var effect = _effects[index];

            if (!ReferenceEquals(effect.View, view))
            {
                continue;
            }

            // WHY: Keep ordered index access to capture incident sources in their retained effect order.
            // ReSharper disable once ForCanBeConvertedToForeach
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

        await IndexTrackedOriginalsAsync(view, after: false, cancellationToken)
            .ConfigureAwait(false);

        // WHY: Keep ordered index access to capture incident sources in their retained effect order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < _effects.Count; index++)
        {
            var effect = _effects[index];

            if (!ReferenceEquals(effect.View, view))
            {
                continue;
            }

            // WHY: Keep ordered index access to capture incident sources in their retained effect order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var selected = 0; selected < effect.Sources.Count; selected++)
            {
                var source = effect.Sources[selected];

                if (source is { Incident: true, Before: { } before })
                {
                    await CaptureIncidentNodeAsync(view, before, cancellationToken)
                        .ConfigureAwait(false);
                }
            }
        }
    }

    private async ValueTask CaptureIncidentNodeAsync(
        View view,
        GraphRelationalMutationRow node,
        CancellationToken cancellationToken
    )
    {
        var store = view.Store;
        var canonical = await store
            .ReadKeyAsync(node, node.Source.Key!, cancellationToken)
            .ConfigureAwait(false);

        var sources = store.Binding.Descriptor.Sources;

        // WHY: Keep ordered index access to capture incident node sources in their frozen order.
        // ReSharper disable once ForCanBeConvertedToForeach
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
                    .BindKeyAsync(source, key, canonical, cancellationToken)
                    .ConfigureAwait(false);

                if (predicates is null)
                {
                    continue;
                }

                // WHY: A node transition can affect untracked originals, but unrelated components
                // cannot depend on that node. Native endpoint predicates bound the impact to its degree.
                await foreach (var row in store
                    .ReadScanRowsAsync(source, predicates, cancellationToken)

                    // WHY: ReadScanRowsAsync already receives the same token;
                    // keep the enumeration cancellation contract explicit.
                    // ReSharper disable once RedundantWithCancellation
                    .WithCancellation(cancellationToken)
                    .ConfigureAwait(false))
                {
                    await RetainIncidentAsync(view, row, cancellationToken)
                        .ConfigureAwait(false);
                }
            }
        }
    }

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    private async ValueTask RetainIncidentAsync(
        View view,
        GraphRelationalMutationRow row,
        CancellationToken cancellationToken
    )
    {
        var retained = false;

        try
        {
            var identities = await IncidentIdentitiesAsync(view, row.Source, cancellationToken)
                .ConfigureAwait(false);

            if (!await identities
                .Before
                .AddAsync(row, cancellationToken)
                .ConfigureAwait(false))
            {
                return;
            }

            SourceEffect? tracked = null;
            var trackedSet = FindTrackedOriginals(view, row.Source);

            if (trackedSet?.Before is { } trackedBefore
                && await trackedBefore
                    .FindOrdinalAsync(row, cancellationToken)
                    .ConfigureAwait(false) is { } ordinal)
            {
                if ((ulong)ordinal >= (ulong)trackedSet.BeforeOwners.Count)
                {
                    throw Invalid("A tracked native identity returned an unknown capture ordinal.");
                }

                tracked = trackedSet.BeforeOwners[(int)ordinal];
            }

            await GraphRelationalMutationRows
                .CaptureKeysAsync(view.Store, row, cancellationToken)
                .ConfigureAwait(false);

            if (tracked is null)
            {
                var locator = new Dictionary<IProperty, object?>();

                var properties = GraphRelationalSourceQuery.Locator(row.Source);

                // WHY: Read physical locator coordinates by index before journaling the untracked incident owner.
                // ReSharper disable once ForCanBeConvertedToForeach
                // ReSharper disable once LoopCanBeConvertedToQuery
                for (var propertyIndex = 0; propertyIndex < properties.Count; propertyIndex++)
                {
                    var property = properties[propertyIndex];

                    locator.Add(property, row.Value(property));
                }

                // WHY: An untracked incident can be changed by a native Host FK cascade.
                // Journal its addressed physical owner before effects, without copying any
                // unrelated source population into the rollback reference relation.
                using var physical = await view
                        .Store
                        .ReadPhysicalRowAsync(row.Source.Metadata, locator, cancellationToken)
                        .ConfigureAwait(false)
                    ?? throw Invalid("A captured incident lost its physical before owner.");
            }

            var reference = _executor.CapturesHostDirect
                ? await GraphRelationalHostEdgeEffects
                    .For(view.Store.Binding.Descriptor)
                    .CaptureAsync(view.Store, row, cancellationToken)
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
        CancellationToken cancellationToken
    )
    {
        // WHY: Keep ordered index access to prepare affected sources in their retained capture order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < _effects.Count; index++)
        {
            var effect = _effects[index];

            if (!ReferenceEquals(effect.View, view))
            {
                continue;
            }

            // WHY: Keep ordered index access to prepare affected sources in their retained capture order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var source = 0; source < effect.Sources.Count; source++)
            {
                if (effect.Sources[source].Before is { } before)
                {
                    await GraphRelationalAdjacencyState
                        .PrepareAsync(
                            view.Store,
                            before,
                            cancellationToken,
                            effect.Entry.State is EntityState.Deleted)
                        .ConfigureAwait(false);
                }
            }
        }

        // WHY: Keep ordered index access to prepare affected sources in their retained capture order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < view.IncidentOriginals.Count; index++)
        {
            var incident = view.IncidentOriginals[index];

            if (incident.Tracked is null)
            {
                await GraphRelationalAdjacencyState
                    .PrepareAsync(view.Store, incident.Before, cancellationToken)
                    .ConfigureAwait(false);
            }
        }
    }

    private static async ValueTask WithdrawIncidentSourcesAsync(
        View view,
        CancellationToken cancellationToken
    )
    {
        // WHY: Keep ordered index access to withdraw retained incident originals in their capture order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < view.IncidentOriginals.Count; index++)
        {
            var incident = view.IncidentOriginals[index];
            await GraphRelationalAdjacencyState
                .WithdrawPreparedAsync(view.Store, incident.Before, cancellationToken)
                .ConfigureAwait(false);

            if (incident.Tracked is { } tracked)
            {
                tracked.AdjacencyWithdrawn = true;
            }
        }
    }

    private async ValueTask FinishIncidentSourcesAsync(
        View view,
        CancellationToken cancellationToken
    )
    {
        // WHY: Keep ordered index access to finish retained incident originals in their capture order.
        // ReSharper disable once ForCanBeConvertedToForeach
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
                    cancellationToken)
                .ConfigureAwait(false);

            if (after is null
                || await GraphRelationalMutationRows
                    .HasChangedAsync(
                        view.Store,
                        incident.Before,
                        after,
                        cancellationToken)
                    .ConfigureAwait(false))
            {
                await view
                    .Store
                    .FinishDerivedStateAsync(incident.Before, after, cancellationToken)
                    .ConfigureAwait(false);

                view.Changed = true;
            }

            if (after is not null)
            {
                await GraphRelationalAdjacencyState
                    .PublishPreparedOriginalAsync(view.Store, after, cancellationToken)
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
                        cancellationToken)
                    .ConfigureAwait(false);
            }
        }

        await PublishNewIncidentSourcesAsync(view, cancellationToken)
            .ConfigureAwait(false);
    }

    private async ValueTask PublishNewIncidentSourcesAsync(
        View view,
        CancellationToken cancellationToken
    )
    {
        // WHY: Keep ordered index access to publish incident source images in their retained effect order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < _effects.Count; index++)
        {
            var effect = _effects[index];

            if (!ReferenceEquals(effect.View, view))
            {
                continue;
            }

            // WHY: Keep ordered index access to publish incident source images in their retained effect order.
            // ReSharper disable once ForCanBeConvertedToForeach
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
                    .ReadKeyAsync(node, node.Source.Key!, cancellationToken)
                    .ConfigureAwait(false);

                // WHY: Keep ordered index access to publish incident source images in their retained effect order.
                // ReSharper disable once ForCanBeConvertedToForeach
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
                            .BindKeyAsync(edge, key, canonical, cancellationToken)
                            .ConfigureAwait(false);

                        if (predicates is null)
                        {
                            continue;
                        }

                        await foreach (var after in store
                            .ReadScanRowsAsync(edge, predicates, cancellationToken)

                            // WHY: ReadScanRowsAsync already receives the same token;
                            // keep the enumeration cancellation contract explicit.
                            // ReSharper disable once RedundantWithCancellation
                            .WithCancellation(cancellationToken)
                            .ConfigureAwait(false))
                        {
                            using (after)
                            {
                                if (await WasCapturedIncidentAsync(view, after, cancellationToken)
                                        .ConfigureAwait(false)
                                    || await IsTrackedAfterAsync(view, after, cancellationToken)
                                        .ConfigureAwait(false))
                                {
                                    continue;
                                }

                                var identities = await IncidentIdentitiesAsync(view, after.Source, cancellationToken)
                                    .ConfigureAwait(false);

                                if (!await identities
                                    .After
                                    .AddAsync(after, cancellationToken)
                                    .ConfigureAwait(false))
                                {
                                    continue;
                                }

                                await store
                                    .FinishDerivedStateAsync(null, after, cancellationToken)
                                    .ConfigureAwait(false);

                                view.Changed = true;

                                if (_executor.CapturesHostDirect)
                                {
                                    await GraphRelationalHostEdgeEffects
                                        .For(store.Binding.Descriptor)
                                        .PublishAsync(_executor, store, null, null, after, cancellationToken)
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
        CancellationToken cancellationToken
    )
    {
        if (!view.HasIncidentTransitions)
        {
            return;
        }

        // WHY: Keep ordered index access to index tracked source images in their retained effect order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < _effects.Count; index++)
        {
            var effect = _effects[index];

            if (!ReferenceEquals(effect.View, view))
            {
                continue;
            }

            // WHY: Keep ordered index access to index tracked source images in their retained effect order.
            // ReSharper disable once ForCanBeConvertedToForeach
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

                var tracked = FindTrackedOriginals(view, row.Source);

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
                        .CreateAsync(view.Store, row.Source, cancellationToken)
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
                        .AddAsync(row, cancellationToken)
                        .ConfigureAwait(false)
                    && !after)
                {
                    Reserve(1);
                    tracked.BeforeOwners.Add(source);
                }
            }
        }
    }

    private static TrackedOriginalSet? FindTrackedOriginals(
        View view,
        GraphSourceDescriptor source
    )
    {
        // WHY: Keep ordered index access to resolve the first retained original for the exact source identity.
        // ReSharper disable once ForCanBeConvertedToForeach
        // ReSharper disable once LoopCanBeConvertedToQuery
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
        CancellationToken cancellationToken
    )
    {
        var tracked = FindTrackedOriginals(view, after.Source);

        return tracked?.After is { } physical
            && await physical
                .ContainsAsync(after, cancellationToken)
                .ConfigureAwait(false);
    }

    private async ValueTask<bool> WasCapturedIncidentAsync(
        View view,
        GraphRelationalMutationRow after,
        CancellationToken cancellationToken
    )
    {
        var identities = await IncidentIdentitiesAsync(view, after.Source, cancellationToken)
            .ConfigureAwait(false);

        return await identities
            .Before
            .ContainsAsync(after, cancellationToken)
            .ConfigureAwait(false);
    }

    private async ValueTask<IncidentIdentities> IncidentIdentitiesAsync(
        View view,
        GraphSourceDescriptor source,
        CancellationToken cancellationToken
    )
    {
        // WHY: Keep ordered index access to resolve incident sets in their retained order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < view.IncidentSets.Count; index++)
        {
            if (ReferenceEquals(view.IncidentSets[index].Before.Source, source))
            {
                return view.IncidentSets[index];
            }
        }

        var before = await GraphRelationalHostPhysicalSet
            .CreateAsync(view.Store, source, cancellationToken)
            .ConfigureAwait(false);

        GraphRelationalHostPhysicalSet? after = null;

        try
        {
            after = await GraphRelationalHostPhysicalSet
                .CreateAsync(view.Store, source, cancellationToken)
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
        GraphRelationalHostEdgeEffects.Reference? BeforeReference
    );
}
