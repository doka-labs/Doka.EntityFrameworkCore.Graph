namespace Doka.EntityFrameworkCore.Graph;

internal static partial class GraphRelationalAdjacencyState
{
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
            CancellationToken cancellationToken
        ) => BuildOnlineAsync(_store, _observed, cancellationToken);

        public ValueTask ActivateAsync(
            CancellationToken cancellationToken
        ) => new(ActivateOnlineAsync(_store, _owner, _observed, cancellationToken));

        public ValueTask WriteStageAsync(
            GraphOnlineRebuildStage stage,
            CancellationToken cancellationToken
        ) => new(
            UpdateOneAsync(
                _store,
                _owner,
                GraphAdjacencyMaintenance.OnlineStage(new RelationalRowValues(null, _owner.Source, null), stage),
                cancellationToken));

        public ValueTask RetireTargetAsync(
            CancellationToken cancellationToken
        ) => new(ClearOnlineGenerationAsync(_store, _observed.Generation, cancellationToken));

        public ValueTask<bool> CleanupAsync(
            CancellationToken cancellationToken
        ) => CleanupOnlineBatchAsync(_store, _observed.Generation, cancellationToken);

        // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
        // ADO.NET exchange them as object.
        public ValueTask AdvanceRevisionAsync(
            ulong previous,
            CancellationToken cancellationToken
        )
        {
            var property = Property(_owner.Source, "OnlineRevision");

            return !GraphAdjacencyMaintenance.TryNextOnlineRevision(previous, CounterMaximum(property), out var next)
                ? throw Invalid("The native online phase revision is exhausted.")
                : new ValueTask(
                    UpdateOneAsync(
                        _store,
                        _owner,
                        new Dictionary<IProperty, object?> { [property] = next },
                        cancellationToken));
        }

        public Exception Failure(
            string message
        ) => Invalid(message);
    }
}
