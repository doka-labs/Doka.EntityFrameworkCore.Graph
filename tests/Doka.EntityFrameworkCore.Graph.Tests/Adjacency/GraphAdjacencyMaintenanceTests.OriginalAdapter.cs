namespace Doka.EntityFrameworkCore.Graph.Tests.Adjacency;

public sealed partial class GraphAdjacencyMaintenanceTests
{
    private readonly struct OriginalAdapter
        : IGraphAdjacencyPublicationRows<int>, IGraphAdjacencyWithdrawalRows<int>
    {
        private readonly Probe _probe;

        public OriginalAdapter(
            Probe probe,
            bool named = true,
            int orientations = 2
        )
        {
            _probe = probe;
            IsMultigraph = named;
            OrientationCount = orientations;
        }

        public bool IsMultigraph { get; }

        public int OrientationCount { get; }

        public GraphAdjacencyPublishedRow ObserveInsertedRow(
            int result
        ) => new(result, GraphAdjacencyEffectProof.ExactProtectedStatement);

        public bool HasRole(
            GraphAdjacencyTableRole role
        ) => true;

        public Exception Failure(
            string message
        ) => new GraphMutationRejectedException(
            GraphMutationRejectionReason.StateInvariantViolation,
            message);

        public ValueTask<ulong> ResolveReferenceAsync(
            GraphAdjacencyTableRole role,
            int endpoint,
            CancellationToken cancellationToken
        )
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (role is GraphAdjacencyTableRole.CompactOriginal)
            {
                _probe.Enter("references", cancellationToken);
            }

            return ValueTask.FromResult(
                true switch
                {
                    _ when role is GraphAdjacencyTableRole.CompactOriginal => 11UL,
                    _ when endpoint == 0 => 12UL,
                    _ => 13UL,
                });
        }

        public ValueTask<int> InsertOwnerAsync(
            GraphAdjacencyOriginalReferences references,
            CancellationToken cancellationToken
        )
        {
            _probe.ReferencesPreserved &= references == new GraphAdjacencyOriginalReferences(11, 12, 13);
            _probe.Enter("owner", cancellationToken);

            return ValueTask.FromResult(1);
        }

        public ValueTask<int> InsertOrientationAsync(
            GraphAdjacencyOriginalReferences references,
            int orientation,
            CancellationToken cancellationToken
        )
        {
            _probe.ReferencesPreserved &= references == new GraphAdjacencyOriginalReferences(11, 12, 13);
            _probe.Enter("arc" + orientation, cancellationToken);

            return ValueTask.FromResult(1);
        }

        public ValueTask<GraphAdjacencyContributionEvidence> ReadContributionAsync(
            GraphAdjacencyOriginalReferences references,
            GraphAdjacencyContributionEvidence published,
            CancellationToken cancellationToken
        )
        {
            _probe.Enter("verify", cancellationToken);

            return ValueTask.FromResult(published);
        }

        public ValueTask<GraphAdjacencyWithdrawal<int>> ReadAddressAsync(
            bool retiring,
            CancellationToken cancellationToken
        )
        {
            _probe.Enter("before", cancellationToken);

            return ValueTask.FromResult(new GraphAdjacencyWithdrawal<int>(_probe.Present, 42));
        }

        public ValueTask<bool> OwnerExistsAsync(
            int state,
            CancellationToken cancellationToken
        ) => ValueTask.FromResult(true);

        public ValueTask<GraphAdjacencyContributionProof> ReadOrientationsAsync(
            int state,
            CancellationToken cancellationToken
        ) => ValueTask.FromResult(
            new GraphAdjacencyContributionProof(
                OrientationCount,
                new GraphAdjacencyContributionEvidence(true, OrientationCount, (1U << OrientationCount) - 1)));

        public bool HasOriginalMap(
            int state
        ) => true;

        public ValueTask<bool> MapReferencedAsync(
            int state,
            CancellationToken cancellationToken
        ) => ValueTask.FromResult(false);

        public ValueTask<GraphAdjacencyDeleteEvidence> DeleteAsync(
            int state,
            GraphAdjacencyTableRole role,
            bool observeAbsence,
            CancellationToken cancellationToken
        )
        {
            Assert.Equal(42, state);
            _probe.Enter(
                role switch
                {
                    GraphAdjacencyTableRole.CompactOriginal => "remove-map",
                    GraphAdjacencyTableRole.MultiOwner => "remove-owner",
                    _ => "remove-arcs",
                },
                cancellationToken);

            return ValueTask.FromResult(
                new GraphAdjacencyDeleteEvidence(
                    role is GraphAdjacencyTableRole.MultiArc or GraphAdjacencyTableRole.SimpleArc
                        ? OrientationCount
                        : 1,
                    GraphAdjacencyEffectProof.Readback));
        }
    }
}
