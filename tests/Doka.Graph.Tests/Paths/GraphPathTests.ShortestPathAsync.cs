namespace Doka.Graph.Tests;

public sealed partial class GraphPathTests
{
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
}
