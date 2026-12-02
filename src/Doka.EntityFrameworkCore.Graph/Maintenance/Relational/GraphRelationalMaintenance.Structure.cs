namespace Doka.EntityFrameworkCore.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal static partial class GraphRelationalMaintenance
{
    private static async Task InspectStructureAsync<TGraphKey, TNodeKey, TEdgeKey>(
        GraphRelationalMutationStore store,
        GraphMutationBinding<TGraphKey> binding,
        Findings<TGraphKey, TNodeKey, TEdgeKey> findings,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        if (await store
            .TryValidateAdjacencyStructureAsync(cancellationToken)
            .ConfigureAwait(false))
        {
            return;
        }

        // WHY: Use indexed traversal of the source list to validate structural populations in their frozen source
        // order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var sourceIndex = 0; sourceIndex < store.Binding.Descriptor.Sources.Count; sourceIndex++)
        {
            var source = store.Binding.Descriptor.Sources[sourceIndex];

            if (source.Kind is not (GraphSourceKind.Node or GraphSourceKind.HostNode or GraphSourceKind.Edge))
            {
                continue;
            }

            await foreach (var row in store
                .ReadScanRowsAsync(source, null, cancellationToken)

                // WHY: ReadScanRowsAsync already receives the same token;
                // keep the enumeration cancellation contract explicit.
                // ReSharper disable once RedundantWithCancellation
                .WithCancellation(cancellationToken)
                .ConfigureAwait(false))
            {
                using (row)
                {
                    try
                    {
                        await ValidateRowAsync<TGraphKey, TNodeKey, TEdgeKey>(store, binding, row, cancellationToken)
                            .ConfigureAwait(false);
                    }
                    catch (Exception failure) when (IsDataFailure(failure))
                    {
                        findings.Add(
                            source.Kind is GraphSourceKind.Edge
                                ? GraphValidationCode.EdgeIdentity
                                : GraphValidationCode.ReferenceIntegrity,
                            "A participating original violates its canonical identity or endpoint contract.");
                    }
                }
            }
        }
    }

    private static async Task ValidateRowAsync<TGraphKey, TNodeKey, TEdgeKey>(
        GraphRelationalMutationStore store,
        GraphMutationBinding<TGraphKey> binding,
        GraphRelationalMutationRow row,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        if (row.Source.Kind is not GraphSourceKind.Edge)
        {
            var key = await store
                .ReadKeyAsync(row, row.Source.Key!, cancellationToken)
                .ConfigureAwait(false);

            using var found = await GraphRelationalAdjacencyState
                    .FindParticipatingNodeAsync(store, key, cancellationToken)
                    .ConfigureAwait(false)
                ?? throw GraphRelationalAdjacencyState.Invalid(
                    "A mapped canonical node is outside its own participating population.");

            return;
        }

        var reference = await GraphRelationalMutationRows
            .ReferenceAsync<TGraphKey, TNodeKey, TEdgeKey>(
                store,
                binding,
                row,
                cancellationToken)
            .ConfigureAwait(false);

        using var logical = await GraphRelationalMutationRows
                .FindAsync(
                    store,
                    store.GraphKey,
                    GraphSourceKind.Edge,
                    GraphSourceKey.Of(reference.Key),
                    cancellationToken)
                .ConfigureAwait(false)
            ?? throw GraphRelationalAdjacencyState.Invalid("A participating edge is absent from its own identity.");

        using var from = await GraphRelationalAdjacencyState
                .FindParticipatingNodeAsync(
                    store,
                    GraphSourceKey.Of(reference.Source),
                    cancellationToken)
                .ConfigureAwait(false)
            ?? throw GraphRelationalAdjacencyState.Invalid(
                "An original source endpoint is outside the graph population.");

        using var to = await GraphRelationalAdjacencyState
                .FindParticipatingNodeAsync(
                    store,
                    GraphSourceKey.Of(reference.Target),
                    cancellationToken)
                .ConfigureAwait(false)
            ?? throw GraphRelationalAdjacencyState.Invalid(
                "An original target endpoint is outside the graph population.");

        var self = await GraphRelationalMutationRows
            .KeyMatchesAsync(
                store,
                to,
                to.Source.Key!,
                GraphSourceKey.Of(reference.Source),
                cancellationToken)
            .ConfigureAwait(false);

        store.Binding.Descriptor.Rules.ValidateEdge(reference.Kind, self);
    }

    private static async Task InspectDerivedAsync<TGraphKey, TNodeKey, TEdgeKey>(
        GraphRelationalMutationStore store,
        Findings<TGraphKey, TNodeKey, TEdgeKey> findings,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        var table = GraphRelationalAdjacencyState.Table(store, GraphAdjacencyTableRole.Scope);
        using var header = await GraphRelationalAdjacencyState
            .FindAsync(
                store,
                table,
                GraphRelationalAdjacencyState.Scope(store, table),
                cancellationToken)
            .ConfigureAwait(false);

        try
        {
            if (header is null)
            {
                throw GraphRelationalAdjacencyState.Invalid("Configured adjacency has no initialized coverage scope.");
            }

            await GraphRelationalAdjacencyState
                .RequireHeaderAsync(store, header, cancellationToken)
                .ConfigureAwait(false);

            await foreach (var generation in GraphRelationalAdjacencyState
                .GenerationsAsync(store, cancellationToken)

                // WHY: GenerationsAsync already receives the same token;
                // keep the enumeration cancellation contract explicit.
                // ReSharper disable once RedundantWithCancellation
                .WithCancellation(cancellationToken)
                .ConfigureAwait(false))
            {
                using (generation)
                {
                    await GraphRelationalAdjacencyState
                        .InspectPopulationAsync(
                            store,
                            GraphRelationalAdjacencyState.Number(generation, "Generation"),
                            message => findings.Add(GraphValidationCode.DerivedState, message),
                            cancellationToken)
                        .ConfigureAwait(false);
                }
            }
        }
        catch (GraphMutationRejectedException failure) when (
            failure.Reason is GraphMutationRejectionReason.StateInvariantViolation)
        {
            findings.Add(
                GraphValidationCode.DerivedState,
                "The configured native derived relation is not complete and exact for its authoritative population.");
        }
    }

    private static async ValueTask<long> CountSourcesAsync(
        GraphRelationalMutationStore store,
        Func<GraphSourceDescriptor, bool> select,
        CancellationToken cancellationToken
    )
    {
        long count = 0;
        var sources = store.Binding.Descriptor.Sources;

        for (var index = 0; index < sources.Count; index++)
        {
            var source = sources[index];

            if (!select(source))
            {
                continue;
            }

            await foreach (var row in store
                .ReadScanRowsAsync(source, null, cancellationToken)

                // WHY: ReadScanRowsAsync already receives the same token;
                // keep the enumeration cancellation contract explicit.
                // ReSharper disable once RedundantWithCancellation
                .WithCancellation(cancellationToken)
                .ConfigureAwait(false))
            {
                using (row)
                {
                    if (await FirstClaimAsync(store, row, index, cancellationToken)
                        .ConfigureAwait(false))
                    {
                        count = checked(count + 1);
                    }
                }
            }
        }

        return count;
    }

    /// <summary>
    /// Counts overlapping aliases once using native key equality and complete physical correspondence.
    /// </summary>
    private static async ValueTask<bool> FirstClaimAsync(
        GraphRelationalMutationStore store,
        GraphRelationalMutationRow row,
        int position,
        CancellationToken cancellationToken
    )
    {
        var named = row.Source.Kind is not GraphSourceKind.Edge || store.Binding.Descriptor.IsMultigraph;
        var key = named
            ? await store
                .ReadKeyAsync(row, row.Source.Key!, cancellationToken)
                .ConfigureAwait(false)
            : null;

        GraphSourceKey? from = null;
        GraphSourceKey? to = null;
        EdgeKind? kind = null;

        if (!named)
        {
            from = await store
                .ReadKeyAsync(row, row.Source.SourceKey!, cancellationToken)
                .ConfigureAwait(false);

            to = await store
                .ReadKeyAsync(row, row.Source.TargetKey!, cancellationToken)
                .ConfigureAwait(false);

            kind = await GraphRelationalMutationRows
                .KindAsync(store, row, cancellationToken)
                .ConfigureAwait(false);
        }

        for (var previous = 0; previous < position; previous++)
        {
            var source = store.Binding.Descriptor.Sources[previous];

            if (source.Kind != row.Source.Kind
                && !(source.Kind is GraphSourceKind.Node or GraphSourceKind.HostNode
                    && row.Source.Kind is GraphSourceKind.Node or GraphSourceKind.HostNode))
            {
                continue;
            }

            var predicates = named
                ? null
                : await GraphRelationalMutationRows
                    .StructureAsync(
                        store,
                        source,
                        store.GraphKey,
                        null,
                        from,
                        to,
                        kind,
                        cancellationToken)
                    .ConfigureAwait(false);

            if (!named
                && predicates is null)
            {
                continue;
            }

            await foreach (var prior in store
                .ReadRowsAsync(
                    source,
                    named
                        ? source.Key
                        : null,
                    key,
                    predicates,
                    cancellationToken)

                // WHY: ReadRowsAsync already receives the same token;
                // keep the enumeration cancellation contract explicit.
                // ReSharper disable once RedundantWithCancellation
                .WithCancellation(cancellationToken)
                .ConfigureAwait(false))
            {
                using (prior)
                {
                    if (await GraphRelationalMutationRows
                        .SamePhysicalAsync(store, row, prior, cancellationToken)
                        .ConfigureAwait(false))
                    {
                        return false;
                    }
                }
            }
        }

        return true;
    }

    private static bool IsDataFailure(
        Exception failure
    ) => failure is
            GraphMutationRejectedException { Reason: GraphMutationRejectionReason.StateInvariantViolation }
            or GraphReferenceException
            or GraphTimeException
            or GraphRecurrenceException
            or GraphDurationException
            or GraphCostContractException
            or GraphCostRangeException
        || failure.GetType() == typeof(GraphException);
}
