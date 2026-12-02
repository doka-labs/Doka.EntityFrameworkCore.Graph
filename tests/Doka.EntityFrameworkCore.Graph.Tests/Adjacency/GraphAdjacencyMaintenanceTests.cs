namespace Doka.EntityFrameworkCore.Graph.Tests.Adjacency;

/// <summary>Verifies the shared maintenance protocol across physical adapter contracts.</summary>
public sealed partial class GraphAdjacencyMaintenanceTests
{
    private readonly struct NodeAdapter : IGraphAdjacencyNodeWithdrawal
    {
        private readonly Probe _probe;

        public NodeAdapter(
            Probe probe
        )
        {
            _probe = probe;
        }

        public ValueTask RemoveIncidentAsync(
            ulong node,
            string endpoint,
            CancellationToken cancellationToken
        )
        {
            Assert.Equal(17UL, node);
            _probe.Enter(endpoint, cancellationToken);

            return ValueTask.CompletedTask;
        }

        public ValueTask RemoveNodeMapAsync(
            ulong node,
            CancellationToken cancellationToken
        )
        {
            Assert.Equal(17UL, node);
            _probe.Enter("node-map", cancellationToken);

            return ValueTask.CompletedTask;
        }
    }

    private sealed class Probe
    {
        internal List<string> Calls { get; } = [];
        internal string? FailureAt { get; init; }
        internal Exception? Failure { get; init; }
        internal bool Present { get; init; } = true;
        internal bool ReferencesPreserved { get; set; } = true;

        public void Enter(
            string stage,
            CancellationToken cancellationToken
        )
        {
            cancellationToken.ThrowIfCancellationRequested();
            Calls.Add(stage);

            if (stage == FailureAt)
            {
                throw Failure!;
            }
        }
    }

    private readonly struct RetirementAdapter : IGraphAdjacencyRetirementRows
    {
        private readonly List<string> _calls;
        private readonly bool _setBased;

        public RetirementAdapter(
            List<string> calls,
            bool setBased
        )
        {
            _calls = calls;
            _setBased = setBased;
        }

        public bool HasRole(
            GraphAdjacencyTableRole role
        ) => true;

        public ValueTask<GraphAdjacencyFenceEvidence> WithdrawScopeFencesAsync(
            CancellationToken cancellationToken
        )
        {
            _calls.Add("fences");

            return ValueTask.FromResult(new GraphAdjacencyFenceEvidence(true, 1, GraphAdjacencyEffectProof.Readback));
        }

        public ValueTask<bool> TryClearDerivedRowsAsync(
            CancellationToken cancellationToken
        )
        {
            _calls.Add("batch");

            return ValueTask.FromResult(_setBased);
        }

        public ValueTask<GraphAdjacencyDeleteEvidence> DeleteRoleAsync(
            GraphAdjacencyTableRole role,
            bool observeAbsence,
            CancellationToken cancellationToken
        )
        {
            _calls.Add(role.ToString());

            return ValueTask.FromResult(new GraphAdjacencyDeleteEvidence(1, GraphAdjacencyEffectProof.Readback));
        }

        public Exception Failure(
            string message
        ) => new InvalidOperationException(message);
    }
}
