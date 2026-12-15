namespace Doka.Graph.Tests;

public sealed partial class GraphPathTests
{
    [Fact]
    public async Task ExploreFindPathAsync_CompleteWitness_FitsAtTheExactCombinedSearchAndOutputCapacity()
    {
        // Arrange
        var source =
            new GraphReadSourceFixture<int>(s_nodesZeroOne, new[] { new TestEdge<int>(1, 0, 1) })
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
}
