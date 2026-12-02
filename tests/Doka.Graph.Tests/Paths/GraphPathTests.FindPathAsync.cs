namespace Doka.Graph.Tests;

public sealed partial class GraphPathTests
{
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
}
