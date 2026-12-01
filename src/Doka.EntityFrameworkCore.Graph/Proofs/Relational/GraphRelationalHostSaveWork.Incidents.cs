namespace Doka.EntityFrameworkCore.Graph;

internal sealed partial class GraphRelationalHostSaveWork
{
    private async Task CaptureIncidentSourcesAsync(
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

    private async Task CaptureIncidentNodeAsync(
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
    private async Task RetainIncidentAsync(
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

    private async Task PrepareAffectedSourcesAsync(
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

    private static async Task WithdrawIncidentSourcesAsync(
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
}
