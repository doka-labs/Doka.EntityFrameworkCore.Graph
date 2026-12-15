namespace Doka.Graph.Tests;

public sealed partial class GraphPathTests
{
    [Fact]
    public async Task ExploreShortestPathAsync_APartialWitnessThat_CannotFitTheFinalStepIsNotPublishedAsAPath()
    {
        // Arrange
        var source =
            new GraphReadSourceFixture<int>(s_nodesZeroOne, new[] { new TestEdge<int>(1, 0, 1) })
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
}
