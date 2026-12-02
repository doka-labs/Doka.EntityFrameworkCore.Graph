namespace Doka.EntityFrameworkCore.Graph.Tests.Adjacency;

public sealed partial class GraphAdjacencyPhysicalPolicyTests
{
    private readonly struct WithdrawalRows : IGraphAdjacencyWithdrawalRows<int>
    {
        private readonly WithdrawalProbe _probe;

        public WithdrawalRows(
            WithdrawalProbe probe
        )
        {
            _probe = probe;
        }

        public bool IsMultigraph => true;

        public Exception Failure(
            string message
        ) => new InvalidOperationException(message);

        public ValueTask<GraphAdjacencyWithdrawal<int>> ReadAddressAsync(
            bool retiring,
            CancellationToken cancellationToken
        ) => ValueTask.FromResult(new GraphAdjacencyWithdrawal<int>(true, 1));

        public ValueTask<bool> OwnerExistsAsync(
            int state,
            CancellationToken cancellationToken
        ) => ValueTask.FromResult(true);

        public ValueTask<GraphAdjacencyContributionProof> ReadOrientationsAsync(
            int state,
            CancellationToken cancellationToken
        )
        {
            _probe.ProvedBefore = true;

            return ValueTask.FromResult(
                new GraphAdjacencyContributionProof(
                    2,
                    new GraphAdjacencyContributionEvidence(true, 2, 3)));
        }

        public bool HasOriginalMap(
            int state
        ) => true;

        public ValueTask<bool> MapReferencedAsync(
            int state,
            CancellationToken cancellationToken
        ) => ValueTask.FromResult(_probe.Referenced);

        public ValueTask<GraphAdjacencyDeleteEvidence> DeleteAsync(
            int state,
            GraphAdjacencyTableRole role,
            bool observeAbsence,
            CancellationToken cancellationToken
        )
        {
            _probe.Deleted.Add(role);

            return ValueTask.FromResult(
                new GraphAdjacencyDeleteEvidence(
                    role is GraphAdjacencyTableRole.MultiArc
                        ? _probe.Removed
                        : 1,
                    _probe.Proof));
        }
    }
}
