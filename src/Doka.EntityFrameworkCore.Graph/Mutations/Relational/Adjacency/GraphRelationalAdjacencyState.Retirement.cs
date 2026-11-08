namespace Doka.EntityFrameworkCore.Graph;

internal static partial class GraphRelationalAdjacencyState
{
    /// <summary>Supplies relational deletion without duplicating generation-fence or dependency policy.</summary>
    private readonly struct RelationalRetirementRows
        : IGraphAdjacencyRetirementRows
    {
        private readonly GraphRelationalMutationStore _store;
        private readonly ulong? _generation;

        public RelationalRetirementRows(
            GraphRelationalMutationStore store,
            ulong? generation = null
        )
        {
            _store = store;
            _generation = generation;
        }

        /// <inheritdoc />
        public bool HasRole(
            GraphAdjacencyTableRole role
        ) => Has(_store, role);

        /// <inheritdoc />
        public async ValueTask<GraphAdjacencyFenceEvidence> WithdrawScopeFencesAsync(
            CancellationToken cancellationToken
        )
        {
            var header = Table(_store, GraphAdjacencyTableRole.Scope);
            using var owner = await FindAsync(_store, header, Scope(_store, header), cancellationToken)
                .ConfigureAwait(false);

            if (owner is null)
            {
                return default;
            }

            var retirement = GraphAdjacencyMaintenance.ScopeFences(
                new RelationalRowValues(null, header, null),
                _store.Binding.Descriptor.Adjacency!.Declaration.OnlineRebuild);

            var changed = await _store
                .UpdateAsync(owner, retirement, cancellationToken)
                .ConfigureAwait(false);

            return new GraphAdjacencyFenceEvidence(true, changed, GraphAdjacencyEffectProof.ExactProtectedStatement);
        }

        /// <inheritdoc />
        public ValueTask<bool> TryClearDerivedRowsAsync(
            CancellationToken cancellationToken
        ) => _generation is null
            ? _store.TryClearAdjacencyAsync(cancellationToken)
            : ValueTask.FromResult(false);

        /// <inheritdoc />
        public async ValueTask<GraphAdjacencyDeleteEvidence> DeleteRoleAsync(
            GraphAdjacencyTableRole role,
            bool observeAbsence,
            CancellationToken cancellationToken
        )
        {
            var table = Table(_store, role);

            var removed = await DeleteRowsAsync(
                    _store,
                    table,
                    _generation is { } number
                        ? Scope(_store, table, number)
                        : null,
                    cancellationToken,
                    scan: _generation is null
                    && role is not
                        (GraphAdjacencyTableRole.Generation or GraphAdjacencyTableRole.Scope))
                .ConfigureAwait(false);

            return new GraphAdjacencyDeleteEvidence(removed, GraphAdjacencyEffectProof.ExhaustedProtectedRows);
        }

        public Exception Failure(
            string message
        ) => Invalid(message);
    }
}
