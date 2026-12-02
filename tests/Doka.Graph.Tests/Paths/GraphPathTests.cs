namespace Doka.Graph.Tests;

/// <summary>Checks minimum hops and stable original-edge witnesses against independent distance algebra.</summary>
public sealed partial class GraphPathTests
{
    // WHY: These literal inputs are only read or copied; sharing avoids per-case array allocations.
    private static readonly int[] s_availableEdgeKeysElevenTwelve = [11, 12];
    private static readonly int[] s_nodeSeven = [7];
    private static readonly int[] s_nodesZeroOne = [0, 1];
    private static readonly int[] s_nodesZeroOneTwo = [0, 1, 2];
    private static readonly int[] s_nodesZeroOneTwoThreeFour = [0, 1, 2, 3, 4];
    private static readonly string[] s_parentAndChild = ["parent", "child"];

    public static TheoryData<int, GraphKind, int> PathCases { get; } = CreateCases();

    private static TestEdge<int> FindOriginal(
        List<TestEdge<int>> edges,
        int key
    )
    {
        // WHY: Search the indexed original edge list directly for the requested stored identity.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < edges.Count; index++)
        {
            if (edges[index].Key == key)
            {
                return edges[index];
            }
        }

        throw new InvalidOperationException("A returned edge identity does not exist in the original relation.");
    }

    private static int[,] Distances(
        List<TestEdge<int>> edges,
        GraphTraversalDirection direction
    )
    {
        var distance = new int[3, 3];

        for (var source = 0; source < 3; source++)
        {
            for (var target = 0; target < 3; target++)
            {
                distance[source, target] = source == target
                    ? 0
                    : 100;
            }
        }

        // WHY: Read indexed edges directly while initializing the independent distance matrix.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < edges.Count; index++)
        {
            var edge = edges[index];
            var from = direction is GraphTraversalDirection.Reverse
                ? edge.Target
                : edge.Source;

            var to = direction is GraphTraversalDirection.Reverse
                ? edge.Source
                : edge.Target;

            distance[from, to] = Math.Min(distance[from, to], 1);

            if (edge.Kind is EdgeKind.Undirected)
            {
                distance[to, from] = Math.Min(distance[to, from], 1);
            }
        }

        // WHY: All-pairs relation relaxation is independent of the implementation's frontier and predecessors.
        for (var pivot = 0; pivot < 3; pivot++)
        {
            for (var source = 0; source < 3; source++)
            {
                for (var target = 0; target < 3; target++)
                {
                    distance[source, target] = Math.Min(
                        distance[source, target],
                        distance[source, pivot] + distance[pivot, target]);
                }
            }
        }

        return distance;
    }

    private static TheoryData<int, GraphKind, int> CreateCases()
    {
        var cases = new TheoryData<int, GraphKind, int>();

        foreach (var kind in new[] { GraphKind.Directed, GraphKind.Undirected, GraphKind.Mixed })
        {
            var combinations = kind is GraphKind.Undirected
                ? 64
                : 512;

            for (var mask = 0; mask < combinations; mask++)
            {
                cases.Add(mask, kind, 0);
                cases.Add(mask, kind, 1);
            }
        }

        return cases;
    }

    /// <summary>Arms on output ownership, then faults later without a public checkpoint-count contract.</summary>
    private sealed class ReconstructionFaultClock : TimeProvider
    {
        private readonly Exception _failure;
        private readonly bool _stealReservations;
        private long _baseline;
        private GraphExecutionScope? _execution;

        internal ReconstructionFaultClock(
            Exception failure,
            bool stealReservations
        )
        {
            _failure = failure;
            _stealReservations = stealReservations;
        }

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        internal bool ObservedOutputOwnership { get; private set; }

        internal bool ReachedLaterStep { get; private set; }

        internal void Arm(
            GraphExecutionScope execution,
            long baseline
        )
        {
            _execution = execution;
            _baseline = baseline;
        }

        public override long GetTimestamp()
        {
            if (_execution is { } execution
                && execution.RetainedRecords > _baseline)
            {
                if (!ObservedOutputOwnership)
                {
                    ObservedOutputOwnership = true;

                    return 0;
                }

                ReachedLaterStep = true;

                if (_stealReservations)
                {
                    // WHY: Force the separate compensation and state-release failures after one step was built.
                    execution.Release(execution.RetainedRecords!.Value);
                }

                throw _failure;
            }

            return 0;
        }
    }
}
