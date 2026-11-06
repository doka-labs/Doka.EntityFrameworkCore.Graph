namespace Doka.EntityFrameworkCore.Graph;

internal static partial class GraphRelationalAdjacencyState
{
    internal const int OnlineBatchSize = GraphAdjacencyMaintenance.OnlineBatchSize;

    /// <summary>Accepts incomplete coverage only for the exact durable, shape-bound online target.</summary>
    private static ulong RequireOnlineCapture(
        GraphRelationalMutationStore store,
        GraphRelationalMutationRow header
    )
    {
        var table = header.Source;
        if (!store.Binding.Descriptor.Adjacency!.Declaration.OnlineRebuild
            || !GraphAdjacencyOnlineState.TryCapture(
                new RelationalOnlineValues(header),
                header.Value(Property(table, "TargetShape")) as byte[],
                Expected(store)
                    .Digest,
                out var generation))
        {
            throw Invalid("An unfinished target has no qualified current online capture ownership.");
        }

        return generation;
    }

    /// <summary>Consumes incomplete coverage only after GenerationsAsync proved exact target ownership.</summary>
    private static bool Partial(
        GraphRelationalMutationRow generation
    ) =>
        generation.Value(Property(generation.Source, "CoverageValidated")) is (byte)0;

    internal static GraphOnlineRebuildObservation ObserveOnline(
        GraphRelationalMutationRow? row,
        GraphOnlineRebuildOperation? operation
    )
    {
        if (row is null
            || row.Source.Metadata.FindProperty("OnlineToken") is null)
        {
            return GraphAdjacencyOnlineState.NoOperation(operation);
        }

        if (!GraphAdjacencyOnlineState.TryObserve(new RelationalOnlineValues(row), operation, out var observed))
        {
            throw Invalid("The online ownership tuple is incomplete or has an unknown durable phase.");
        }

        return observed;
    }

    /// <summary>Applies one bounded capture/build or protected publication transition.</summary>
    internal static async ValueTask<GraphOnlineRebuildObservation> ExecuteOnlineAsync(
        GraphRelationalMutationStore store,
        GraphOnlineRebuildOperation operation,
        GraphRebuildPhaseKind phase,
        CancellationToken token
    )
    {
        await store
            .ProtectOnlinePhaseAsync(token)
            .ConfigureAwait(false);

        var header = Table(store, GraphAdjacencyTableRole.Scope);
        using var owner = await FindAsync(store, header, Scope(store, header), token)
                .ConfigureAwait(false)
            ?? throw Invalid("Online rebuilding requires an existing complete active guard.");

        await RequireHeaderAsync(store, owner, token)
            .ConfigureAwait(false);

        var observed = ObserveOnline(owner, operation);

        if (phase is GraphRebuildPhaseKind.PrepareCapture)
        {
            await PrepareOnlineAsync(store, owner, operation, token)
                .ConfigureAwait(false);
        }
        else
        {
            if (!observed.MatchesOperation
                || operation.Generation != observed.Generation
                || operation.PreviousGeneration != observed.PreviousGeneration)
            {
                throw Invalid("The online phase does not own the current complete durable rebuilding tuple.");
            }

            await GraphAdjacencyMaintenance
                .ExecuteOnlinePhaseAsync(
                    new RelationalOnlineRows(store, owner, observed),
                    observed,
                    phase,
                    token)
                .ConfigureAwait(false);
        }

        using var final = await FindAsync(store, header, Scope(store, header), token)
                .ConfigureAwait(false)
            ?? throw Invalid("The online phase lost its protected durable ownership row.");

        return ObserveOnline(final, operation);
    }

    private static async ValueTask PrepareOnlineAsync(
        GraphRelationalMutationStore store,
        GraphRelationalMutationRow owner,
        GraphOnlineRebuildOperation operation,
        CancellationToken token
    )
    {
        var header = owner.Source;
        var previous = Number(owner, "ActiveGeneration");
        var current = ObserveOnline(owner, null);

        if (!GraphAdjacencyMaintenance.CanPrepareOnline(current))
        {
            throw Invalid("An unfinished online rebuild must be explicitly recovered before starting another.");
        }

        var next = Number(owner, "NextGeneration");

        GraphAdjacencyMaintenance.RequireGenerationCounter(next, CounterMaximum(Property(header, "NextGeneration")));

        await foreach (var retained in GenerationsAsync(store, token)
            .ConfigureAwait(false))
        {
            using (retained)
            {
                GraphAdjacencyMaintenance.RequireAllocationAfterRetained(Number(retained, "Generation"), next);
            }
        }

        var shape = Expected(store);
        var generations = Table(store, GraphAdjacencyTableRole.Generation);
        var values = GraphAdjacencyMaintenance.GenerationRow(
            Scope(store, generations),
            new RelationalRowValues(null, generations, null),
            next,
            shape);

        _ = await store
            .InsertAsync(generations, values, [], token)
            .ConfigureAwait(false);

        operation.Generation = next;
        operation.PreviousGeneration = previous;
        var assignments = GraphAdjacencyMaintenance.TargetAllocation(
            new RelationalRowValues(null, header, null),
            next,
            shape,
            false);

        foreach (var pair in GraphAdjacencyMaintenance.OnlineCapture(
            new RelationalRowValues(null, header, null),
            operation))
        {
            assignments.Add(pair.Key, pair.Value);
        }

        await UpdateOneAsync(store, owner, assignments, token)
            .ConfigureAwait(false);
    }

    private static async ValueTask<bool> BuildOnlineAsync(
        GraphRelationalMutationStore store,
        GraphRelationalMutationRow owner,
        GraphOnlineRebuildObservation observed,
        CancellationToken token
    )
    {
        var remaining = OnlineBatchSize;
        var sources = store.Binding.Descriptor.Sources;

        for (var pass = 0; pass < 2 && remaining > 0; pass++)
        {
            for (var index = 0; index < sources.Count && remaining > 0; index++)
            {
                var source = sources[index];
                var node = source.Kind is GraphSourceKind.Node or GraphSourceKind.HostNode;

                if (!GraphAdjacencyMaintenance.ParticipatesInOnlinePass(
                    source.Kind,
                    Has(store, GraphAdjacencyTableRole.CompactNode),
                    pass))
                {
                    continue;
                }

                await foreach (var row in store
                    .ReadOnlineMissingRowsAsync(
                        source,
                        observed.Generation,
                        remaining,
                        token)
                    .ConfigureAwait(false))
                {
                    using (row)
                    {
                        if (node)
                        {
                            _ = await NodeAsync(store, observed.Generation, row, true, token)
                                .ConfigureAwait(false);
                        }
                        else
                        {
                            _ = await PutOriginalAsync(store, observed.Generation, row, token, true)
                                .ConfigureAwait(false);
                        }

                        remaining = GraphAdjacencyMaintenance.ConsumeOnlineBatch(remaining, 1);
                    }
                }
            }
        }

        return remaining > 0;
    }

    private static async ValueTask ActivateOnlineAsync(
        GraphRelationalMutationStore store,
        GraphRelationalMutationRow owner,
        GraphOnlineRebuildObservation observed,
        CancellationToken token
    )
    {
        // WHY: A compatible Host context is more than the same CLR model/store/key. Its actual
        // late-bound source filters must preserve the complete active guard during replacement.
        // Native relation validation proves that population, including SQL equality and joins,
        // without serializing getters or rejecting all contexts with different CLR inputs.
        await foreach (var retained in GenerationsAsync(store, token)
            .ConfigureAwait(false))
        {
            using (retained)
            {
                var number = Number(retained, "Generation");

                if (number != observed.Generation)
                {
                    await RequirePopulationAsync(store, number, token)
                        .ConfigureAwait(false);
                }
            }
        }

        await RequirePopulationAsync(store, observed.Generation, token)
            .ConfigureAwait(false);

        var generations = Table(store, GraphAdjacencyTableRole.Generation);
        using var generation = await FindAsync(
                    store,
                    generations,
                    Scope(store, generations, observed.Generation),
                    token)
                .ConfigureAwait(false)
            ?? throw Invalid("The current target generation is absent.");

        await UpdateOneAsync(
                store,
                generation,
                new Dictionary<IProperty, object?>
                {
                    [Property(generations, "CoverageValidated")] = (byte)1,
                },
                token)
            .ConfigureAwait(false);

        var shape = Expected(store);
        var header = owner.Source;
        await UpdateOneAsync(
                store,
                owner,
                GraphAdjacencyMaintenance.ActivePublication(
                    new RelationalRowValues(null, header, null),
                    observed.Generation,
                    shape.Digest,
                    true),
                token)
            .ConfigureAwait(false);
    }

    /// <summary>Deletes at most one batch of physical rows in dependency order, including generation rows.</summary>
    private static async ValueTask<bool> CleanupOnlineBatchAsync(
        GraphRelationalMutationStore store,
        ulong active,
        CancellationToken token
    )
    {
        var remaining = OnlineBatchSize;

        await foreach (var generation in GenerationsAsync(store, token, false)
            .ConfigureAwait(false))
        {
            using (generation)
            {
                var number = Number(generation, "Generation");

                if (number == active)
                {
                    continue;
                }

                remaining = await GraphAdjacencyMaintenance
                    .CleanupOnlineRolesAsync(
                        new RelationalCleanupRows(store, number),
                        remaining,
                        token)
                    .ConfigureAwait(false);

                if (remaining == 0)
                {
                    return false;
                }
            }
        }

        return true;
    }

    private static async ValueTask ClearOnlineGenerationAsync(
        GraphRelationalMutationStore store,
        ulong generation,
        CancellationToken token
    )
    {
        await GraphAdjacencyMaintenance
            .RetireAsync(
                new RelationalRetirementRows(store, generation),
                GraphAdjacencyRetirementScope.Generation,
                token)
            .ConfigureAwait(false);
    }

    private readonly struct RelationalCleanupRows : IGraphAdjacencyOnlineCleanupRows
    {
        private readonly GraphRelationalMutationStore _store;
        private readonly ulong _generation;

        public RelationalCleanupRows(
            GraphRelationalMutationStore store,
            ulong generation
        )
        {
            _store = store;
            _generation = generation;
        }

        public bool HasRole(
            GraphAdjacencyTableRole role
        ) => Has(_store, role);

        public async ValueTask<long> DeleteRetiredRoleAsync(
            GraphAdjacencyTableRole role,
            int maximum,
            CancellationToken token
        )
        {
            long removed = 0;
            var table = Table(_store, role);

            await foreach (var row in _store
                .ReadRowsAsync(
                    table,
                    _store.GraphKey,
                    null,
                    null,
                    Scope(_store, table, _generation),
                    token,
                    maximumRows: maximum)
                .ConfigureAwait(false))
            {
                using (row)
                {
                    if (await _store
                            .DeleteAsync(row, token)
                            .ConfigureAwait(false)
                        != 1)
                    {
                        throw Invalid("A protected cleanup row could not be removed exactly once.");
                    }

                    removed++;
                }
            }

            return removed;
        }
    }

    private readonly struct RelationalOnlineRows : IGraphAdjacencyOnlinePhaseRows
    {
        private readonly GraphRelationalMutationStore _store;
        private readonly GraphRelationalMutationRow _owner;
        private readonly GraphOnlineRebuildObservation _observed;

        public RelationalOnlineRows(
            GraphRelationalMutationStore store,
            GraphRelationalMutationRow owner,
            GraphOnlineRebuildObservation observed
        )
        {
            _store = store;
            _owner = owner;
            _observed = observed;
        }

        public ValueTask<bool> BuildAsync(
            CancellationToken token
        ) => BuildOnlineAsync(_store, _owner, _observed, token);

        public ValueTask ActivateAsync(
            CancellationToken token
        ) => ActivateOnlineAsync(_store, _owner, _observed, token);

        public ValueTask WriteStageAsync(
            GraphOnlineRebuildStage stage,
            CancellationToken token
        ) =>
            UpdateOneAsync(
                _store,
                _owner,
                GraphAdjacencyMaintenance.OnlineStage(new RelationalRowValues(null, _owner.Source, null), stage),
                token);

        public ValueTask RetireTargetAsync(
            CancellationToken token
        ) =>
            ClearOnlineGenerationAsync(_store, _observed.Generation, token);

        public ValueTask<bool> CleanupAsync(
            CancellationToken token
        ) =>
            CleanupOnlineBatchAsync(_store, _observed.Generation, token);

        public ValueTask AdvanceRevisionAsync(
            ulong previous,
            CancellationToken token
        )
        {
            var property = Property(_owner.Source, "OnlineRevision");
            if (!GraphAdjacencyMaintenance.TryNextOnlineRevision(previous, CounterMaximum(property), out var next))
            {
                throw Invalid("The native online phase revision is exhausted.");
            }

            return UpdateOneAsync(_store, _owner, new Dictionary<IProperty, object?> { [property] = next }, token);
        }

        public Exception Failure(
            string message
        ) => Invalid(message);
    }

    /// <summary>Keeps relational mapped scalar decoding outside shared durable ownership interpretation.</summary>
    private readonly struct RelationalOnlineValues : IGraphAdjacencyOnlineValues
    {
        private readonly GraphRelationalMutationRow _row;

        public RelationalOnlineValues(
            GraphRelationalMutationRow row
        )
        {
            _row = row;
        }

        /// <inheritdoc />
        public object? Read(
            GraphAdjacencyOnlineCoordinate coordinate
        ) =>
            _row.Value(Property(_row.Source, GraphAdjacencyOnlineState.ColumnName(coordinate)));
    }
}
