namespace Doka.EntityFrameworkCore.Graph.Tests.Adjacency;

/// <summary>Exercises shared physical decisions with adverse native evidence and interrupted phases.</summary>
public sealed partial class GraphAdjacencyPhysicalPolicyTests
{
    private static readonly string[] s_completeCleanup = ["Cleaning", "cleanup", "Cleaned", "revision:4"];
    private static readonly string[] s_partialCleanup = ["Cleaning", "cleanup", "revision:4"];

    private static GraphOnlineRebuildObservation Observation(
        GraphOnlineRebuildStage stage
    ) => new(
        true,
        2,
        1,
        stage,
        stage is GraphOnlineRebuildStage.Activated or GraphOnlineRebuildStage.Cleaning
            ? 2UL
            : 1UL,
        stage is GraphOnlineRebuildStage.Capturing or GraphOnlineRebuildStage.Built
            ? 2UL
            : null,
        new byte[32],
        4);

    private sealed class CompactProbe
    {
        internal Queue<ulong?> Reads { get; init; } = new();
        internal GraphAdjacencyCompactAllocation Allocation { get; init; }
        internal int Allocations { get; set; }
        internal Exception? ObservedConflict { get; set; }
    }

    private readonly struct CompactRows : IGraphAdjacencyCompactRows
    {
        private readonly CompactProbe _probe;

        public CompactRows(
            CompactProbe probe
        )
        {
            _probe = probe;
        }

        public ValueTask<ulong?> ReadAsync(
            Exception? conflict,
            CancellationToken cancellationToken
        )
        {
            cancellationToken.ThrowIfCancellationRequested();
            _probe.ObservedConflict = conflict;

            return ValueTask.FromResult(_probe.Reads.Dequeue());
        }

        public ValueTask<GraphAdjacencyCompactAllocation> AllocateAsync(
            CancellationToken cancellationToken
        )
        {
            cancellationToken.ThrowIfCancellationRequested();
            _probe.Allocations++;

            return ValueTask.FromResult(_probe.Allocation);
        }

        public Exception Failure(
            string message
        ) => new InvalidOperationException(message);
    }

    private sealed class WithdrawalProbe
    {
        internal int Removed { get; init; } = 2;
        internal GraphAdjacencyEffectProof Proof { get; init; } = GraphAdjacencyEffectProof.Readback;
        internal bool Referenced { get; init; }
        internal bool ProvedBefore { get; set; }
        internal List<GraphAdjacencyTableRole> Deleted { get; } = [];
    }

    private sealed class OnlineProbe
    {
        internal bool Complete { get; init; }
        internal Exception? Failure { get; init; }
        internal List<string> Calls { get; } = [];
    }

    private readonly struct CleanupRows : IGraphAdjacencyOnlineCleanupRows
    {
        private readonly List<GraphAdjacencyTableRole> _calls;
        private readonly int _removed;

        public CleanupRows(
            List<GraphAdjacencyTableRole> calls,
            int removed
        )
        {
            _calls = calls;
            _removed = removed;
        }

        public bool HasRole(
            GraphAdjacencyTableRole role
        ) => true;

        public ValueTask<long> DeleteRetiredRoleAsync(
            GraphAdjacencyTableRole role,
            int maximum,
            CancellationToken cancellationToken
        )
        {
            _calls.Add(role);
            return ValueTask.FromResult((long)_removed);
        }
    }
}
