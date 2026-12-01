namespace Doka.EntityFrameworkCore.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal sealed partial class GraphRelationalHostSaveWork
{
    private async Task FinishIncidentSourcesAsync(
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

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    private async Task PublishNewIncidentSourcesAsync(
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

    private async Task IndexTrackedOriginalsAsync(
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
