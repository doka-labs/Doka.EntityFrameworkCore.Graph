namespace Doka.Graph.Tests;

public sealed partial class DijkstraSearchTests
{
    [Fact]
    public async Task
        ExploreMinimumCostAsync_Exploratory_StopTransfersAnAlreadyOwnedCandidateWithoutClaimingOptimality()
    {
        // Arrange
        var source = new GraphCostReadSourceFixture<int, long>(
            [0, 1, 2, 3],
            [
                new CostTestEdge<int, long>(1, 0, 3, 10),
                new CostTestEdge<int, long>(2, 0, 1, 1),
                new CostTestEdge<int, long>(3, 1, 2, 1),
                new CostTestEdge<int, long>(4, 2, 3, 1),
            ]);

        var options = new GraphQueryOptions
        {
            MaxExaminedTransitions = 5,
            MaxRetainedSearchStates = 1000,
        };

        // Act
        var result = await GraphCostTraversal
            .ForLong(source)
            .ExploreMinimumCostAsync(
                0,
                3,
                options: options,
                direction: GraphTraversalDirection.Forward,
                cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.False(result.IsComplete);
        Assert.Equal(GraphStopReason.TransitionLimit, result.StopReason);
        Assert.Null(result.ProvenResult);
        Assert.Equal(10, result.Candidate!.Cost);
        Assert.Equal(1, result.Candidate.Count);
        Assert.Equal(1, result.Candidate.Path[0].Edge.Key);
        Assert.Equal(0, source.LastExecution!.RetainedRecords);
    }
}
