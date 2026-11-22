namespace Doka.Graph.Tests;

/// <summary>Checks minimum hops and stable original-edge witnesses against independent distance algebra.</summary>
public sealed class GraphPathTests
{
    // WHY: These literal inputs are only read or copied; sharing avoids per-case array allocations.
    private static readonly int[] s_availableEdgeKeysElevenTwelve = [11, 12];
    private static readonly int[] s_nodeSeven = [7];
    private static readonly int[] s_nodesZeroOne = [0, 1];
    private static readonly int[] s_nodesZeroOneTwo = [0, 1, 2];
    private static readonly int[] s_nodesZeroOneTwoThreeFour = [0, 1, 2, 3, 4];
    private static readonly string[] s_parentAndChild = ["parent", "child"];

    public static TheoryData<int, GraphKind, int> PathCases { get; } = CreateCases();

    [Theory]
    [MemberData(nameof(PathCases))]
    public async Task ShortestPathAsync_MinimumHopPaths_MatchIndependentAllPairsDistances(
        int mask,
        GraphKind kind,
        int rawDirection
    )
    {
        // Arrange
        var direction = (GraphTraversalDirection)rawDirection;
        var edges = GraphTraversalTests.BuildEdges(mask, kind);
        var expected = Distances(edges, direction)[0, 2];
        var source = new GraphReadSourceFixture<int>(
            s_nodesZeroOneTwo,
            edges,
            new GraphRules(kind, true, true));

        var traversal = new GraphTraversal<string, int, int>(source);

        // Act
        var result = await traversal.ShortestPathAsync(
            0,
            2,
            direction,
            options: null,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        if (expected == 100)
        {
            Assert.Equal(GraphPathOutcome.NoRoute, result.Outcome);
            Assert.Null(result.Path);

            return;
        }

        Assert.Equal(GraphPathOutcome.Found, result.Outcome);
        var path = Assert.IsType<GraphPath<string, int, int>>(result.Path);
        Assert.Equal(expected, path.Count);
        Assert.Equal(0, path.Start.Key);
        Assert.Equal(2, path.End.Key);
        var previous = 0;

        // WHY: Validate indexed path steps in order while carrying the preceding endpoint.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < path.Count; index++)
        {
            var step = path[index];
            Assert.Equal(previous, step.From.Key);
            var original = FindOriginal(edges, step.Edge.Key);
            Assert.Equal(original.Source, step.Edge.Source);
            Assert.Equal(original.Target, step.Edge.Target);
            Assert.Equal(original.Kind, step.Edge.Kind);
            Assert.Equal("fixture", step.Edge.Graph.Key);

            if (original.Kind is EdgeKind.Directed)
            {
                Assert.Equal(direction is GraphTraversalDirection.Reverse, step.IsReversed);
            }

            Assert.True(
                (step.From.Key == original.Source && step.To.Key == original.Target)
                || ((original.Kind is EdgeKind.Undirected || direction is GraphTraversalDirection.Reverse)
                    && step.From.Key == original.Target
                    && step.To.Key == original.Source));

            previous = step.To.Key;
        }

        Assert.Equal(2, previous);
        Assert.Equal(0, source.LiveCursors);
        Assert.Equal(2, source.InspectCalls);
    }

    [Fact]
    public async Task ShortestPathAsync_AlreadyAtAnIsolatedTarget_ReturnsAnEmptyPathWithoutSearchRecords()
    {
        // Arrange
        var source = new GraphReadSourceFixture<int>(s_nodeSeven, Array.Empty<TestEdge<int>>());
        var traversal = new GraphTraversal<string, int, int>(source);
        var options = new GraphQueryOptions
        {
            MaxRetainedSearchStates = 0,
            MaxExaminedTransitions = 0,
        };

        // Act
        var result = await traversal.ShortestPathAsync(
            7,
            7,
            options: options,
            direction: GraphTraversalDirection.Forward,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        var path = Assert.IsType<GraphPath<string, int, int>>(result.Path);
        Assert.Equal(GraphPathOutcome.Found, result.Outcome);
        Assert.Empty(path);
        Assert.Equal(7, path.Start.Key);
        Assert.Equal(path.Start, path.End);
        Assert.Equal(0, source.OpenCalls);
        Assert.Equal(0, source.LastExecution!.RetainedRecords);
    }

    [Fact]
    public async Task FindPathAsync_ExcludedExistingTarget_ProducesAProvedNoRouteResult()
    {
        // Arrange
        var source = GraphTraversalTests.Chain();
        source.Exclude(2);
        var traversal = new GraphTraversal<string, int, int>(source);

        // Act
        var result = await traversal.FindPathAsync(
            0,
            2,
            direction: GraphTraversalDirection.Forward,
            options: null,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(GraphPathOutcome.NoRoute, result.Outcome);
        Assert.Null(result.Path);
        Assert.Equal(2, source.InspectCalls);
        Assert.Equal(0, source.OpenCalls);
    }

    [Fact]
    public async Task ShortestPathAsync_ReverseUndirectedStep_RetainsItsOriginalEndpointsAndIdentity()
    {
        // Arrange
        var source = new GraphReadSourceFixture<string>(
            s_parentAndChild,
            new[] { new TestEdge<string>(41, "parent", "child", EdgeKind.Undirected) },
            new GraphRules(GraphKind.Undirected));

        var traversal = new GraphTraversal<string, string, int>(source);

        // Act
        var result = await traversal.ShortestPathAsync(
            "child",
            "parent",
            direction: GraphTraversalDirection.Forward,
            options: null,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        var step = Assert.Single(Assert.IsType<GraphPath<string, string, int>>(result.Path));
        Assert.Equal("child", step.From.Key);
        Assert.Equal("parent", step.To.Key);
        Assert.Equal("parent", step.Edge.Source);
        Assert.Equal("child", step.Edge.Target);
        Assert.Equal(41, step.Edge.Key);
        Assert.True(step.IsReversed);
    }

    [Fact]
    public async Task FindPathAsync_ParallelEdges_RetainOneRealOriginalIdentityRatherThanAnEndpointCount()
    {
        // Arrange
        var source = new GraphReadSourceFixture<int>(
            s_nodesZeroOne,
            new[] { new TestEdge<int>(11, 0, 1), new TestEdge<int>(12, 0, 1) });

        var traversal = new GraphTraversal<string, int, int>(source);

        // Act
        var result = await traversal.FindPathAsync(
            0,
            1,
            direction: GraphTraversalDirection.Forward,
            options: null,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        var step = Assert.Single(Assert.IsType<GraphPath<string, int, int>>(result.Path));
        Assert.Contains(step.Edge.Key, s_availableEdgeKeysElevenTwelve);
        Assert.Equal(0, step.From.Key);
        Assert.Equal(1, step.To.Key);
    }

    [Fact]
    public async Task ShortestPathAsync_PathWitness_RemainsStableAfterBuffersClearAndALaterReverseSearch()
    {
        // Arrange
        var source = GraphTraversalTests.Chain();
        var traversal = new GraphTraversal<string, int, int>(source);

        // Act
        var first = await traversal.ShortestPathAsync(
            0,
            2,
            direction: GraphTraversalDirection.Forward,
            options: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var second = await traversal.ShortestPathAsync(
            2,
            0,
            GraphTraversalDirection.Reverse,
            options: null,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        var firstPath = Assert.IsType<GraphPath<string, int, int>>(first.Path);
        var secondPath = Assert.IsType<GraphPath<string, int, int>>(second.Path);
        Assert.Collection(firstPath, step => Assert.Equal(1, step.Edge.Key), step => Assert.Equal(2, step.Edge.Key));
        Assert.Collection(secondPath, step => Assert.Equal(2, step.Edge.Key), step => Assert.Equal(1, step.Edge.Key));
        Assert.False(firstPath[0].IsReversed);
        Assert.True(secondPath[0].IsReversed);
        Assert.Equal(0, firstPath.Start.Key);
        Assert.Equal(2, firstPath.End.Key);
    }

    [Fact]
    public async Task ExploreShortestPathAsync_APartialWitnessThat_CannotFitTheFinalStepIsNotPublishedAsAPath()
    {
        // Arrange
        var source = new GraphReadSourceFixture<int>(s_nodesZeroOne, new[] { new TestEdge<int>(1, 0, 1) })
        {
            BatchSize = 1,
        };

        var traversal = new GraphTraversal<string, int, int>(source);
        var options = new GraphQueryOptions { MaxRetainedSearchStates = 9 };

        // Act
        var result = await traversal.ExploreShortestPathAsync(
            0,
            1,
            options: options,
            direction: GraphTraversalDirection.Forward,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Null(result.Result);
        Assert.False(result.IsComplete);
        Assert.Equal(GraphStopReason.RetainedStateLimit, result.StopReason);
        Assert.Equal(0, source.LastExecution!.RetainedRecords);
    }

    [Fact]
    public async Task ExploreFindPathAsync_CompleteWitness_FitsAtTheExactCombinedSearchAndOutputCapacity()
    {
        // Arrange
        var source = new GraphReadSourceFixture<int>(s_nodesZeroOne, new[] { new TestEdge<int>(1, 0, 1) })
        {
            BatchSize = 1,
        };

        var traversal = new GraphTraversal<string, int, int>(source);
        var options = new GraphQueryOptions { MaxRetainedSearchStates = 10 };

        // Act
        var result = await traversal.ExploreFindPathAsync(
            0,
            1,
            options: options,
            direction: GraphTraversalDirection.Forward,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.True(result.IsComplete);
        Assert.Equal(GraphStopReason.Completed, result.StopReason);
        Assert.Equal(GraphPathOutcome.Found, result.Result!.Outcome);
        Assert.Single(result.Result.Path!);
        Assert.Equal(0, source.LastExecution!.RetainedRecords);
    }

    [Fact]
    public async Task ExploreShortestPathAsync_CompletedExploration_DistinguishesNoRouteFromIncompleteUnknown()
    {
        // Arrange
        var source = new GraphReadSourceFixture<int>(s_nodesZeroOne, Array.Empty<TestEdge<int>>());
        var traversal = new GraphTraversal<string, int, int>(source);

        // Act
        var result = await traversal.ExploreShortestPathAsync(
            0,
            1,
            direction: GraphTraversalDirection.Forward,
            options: null,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.True(result.IsComplete);
        Assert.Equal(GraphPathOutcome.NoRoute, result.Result!.Outcome);
        Assert.Null(result.Result.Path);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task ShortestPathAsync_MinimumHopProof_DoesNotFollowALongerLastDiscoveredBranchFirst(
        int rawDirection
    )
    {
        // Arrange
        var direction = (GraphTraversalDirection)rawDirection;
        var source = new GraphReadSourceFixture<int>(
            s_nodesZeroOneTwoThreeFour,
            new[]
            {
                new TestEdge<int>(1, 0, 1),
                new TestEdge<int>(2, 0, 2),
                new TestEdge<int>(3, 1, 3),
                new TestEdge<int>(4, 2, 4),
                new TestEdge<int>(5, 4, 3),
            });

        var traversal = new GraphTraversal<string, int, int>(source);
        var start = direction is GraphTraversalDirection.Forward
            ? 0
            : 3;

        var target = direction is GraphTraversalDirection.Forward
            ? 3
            : 0;

        // Act
        var result = await traversal.ShortestPathAsync(
            start,
            target,
            direction,
            options: null,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        var path = Assert.IsType<GraphPath<string, int, int>>(result.Path);
        Assert.Equal(GraphPathOutcome.Found, result.Outcome);
        Assert.Equal(2, path.Count);
        Assert.Equal(start, path.Start.Key);
        Assert.Equal(target, path.End.Key);
        Assert.Equal(1, path[0].To.Key);
        Assert.Equal(0, source.LiveCursors);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Create_ReconstructionFailureAfterTheFirstStep_PreservesPrimaryAndAttemptsEveryOwner(
        bool stealReservations
    )
    {
        // Arrange
        var primary = new InvalidOperationException("reconstruction clock");
        var clock = new ReconstructionFaultClock(primary, stealReservations);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions
            {
                MaxElapsedTime = TimeSpan.FromTicks(10),
                MaxRetainedSearchStates = 20,
            },
            timeProvider: clock,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var state = new GraphSearchState<int, int>(execution, EqualityComparer<int>.Default, true, true);
        var root = state.Seed(0);
        var firstArc = new GraphArc<int, int>(
            1,
            11,
            EdgeKind.Directed,
            false,
            true,
            true,
            false);

        state.Discover(in firstArc, root, false, out var firstIndex);
        var secondArc = new GraphArc<int, int>(
            2,
            12,
            EdgeKind.Directed,
            false,
            true,
            true,
            false);

        state.Discover(in secondArc, firstIndex, false, out var targetIndex);
        var ownedBeforeProjection = execution.RetainedRecords!.Value;
        clock.Arm(execution, ownedBeforeProjection);

        // Act
        var failure = Record.Exception(() =>
            GraphPathReconstruction.Create(new GraphReference<string>("fixture"), state, targetIndex, execution));

        var ownedAfterProjectionFailure = execution.RetainedRecords;
        var reconstructionFailure = failure;
        failure = GraphReadCleanup.Capture(state, failure);

        // Assert
        Assert.True(clock.ObservedOutputOwnership);
        Assert.True(clock.ReachedLaterStep);

        if (stealReservations)
        {
            var reconstructionFailures = Assert.IsType<AggregateException>(reconstructionFailure)
                .InnerExceptions;

            Assert.Contains(reconstructionFailures, value => ReferenceEquals(primary, value));
            var projectionRelease = Assert.Single(reconstructionFailures, value => !ReferenceEquals(primary, value));

            var failures = Assert
                .IsType<AggregateException>(failure)
                .Flatten()
                .InnerExceptions;

            Assert.Contains(failures, value => ReferenceEquals(primary, value));
            Assert.Contains(failures, value => ReferenceEquals(projectionRelease, value));
            var stateRelease = Assert.Single(
                failures,
                value => !ReferenceEquals(primary, value) && !ReferenceEquals(projectionRelease, value));

            Assert.IsType<InvalidOperationException>(projectionRelease);
            Assert.IsType<InvalidOperationException>(stateRelease);
            Assert.Equal(3, failures.Count);
            Assert.Equal(0, ownedAfterProjectionFailure);
        }
        else
        {
            Assert.Same(primary, failure);
            Assert.Equal(ownedBeforeProjection, ownedAfterProjectionFailure);
        }

        Assert.Equal(0, execution.RetainedRecords);
    }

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
