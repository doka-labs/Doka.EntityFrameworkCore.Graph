namespace Doka.Graph.Tests;

public sealed partial class BellmanFordSearchTests
{
    [Fact]
    public async Task ExploreMinimumSignedCostAsync_UnrepresentableProvisionalTarget_DoesNotPreventALaterExactWinner()
    {
        // Arrange
        var source = new GraphCostReadSourceFixture<int, long>(
            [0, 1, 2, 3],
            [
                new CostTestEdge<int, long>(1, 0, 1, long.MaxValue),
                new CostTestEdge<int, long>(2, 0, 2, 0),
                new CostTestEdge<int, long>(3, 1, 3, 1),
                new CostTestEdge<int, long>(4, 2, 3, 0),
            ]);

        // Act
        var result = await GraphCostTraversal
            .ForLong(source)
            .ExploreMinimumSignedCostAsync(
                0,
                3,
                direction: GraphTraversalDirection.Forward,
                options: null,
                cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.True(result.IsComplete);
        Assert.Equal(GraphSignedCostOutcome.Found, result.ProvenResult!.Outcome);
        Assert.Equal(0, result.ProvenResult.Path!.Cost);
        Assert.Equal(2, result.ProvenResult.Path.Count);
        Assert.Same(result.ProvenResult.Path, result.Candidate);
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(4, false)]
    [InlineData(5, true)]
    public async Task ExploreMinimumSignedCostAsync_Shared_WorkStopDuringRelevanceOrRoundsRemainsUnknown(
        long limit,
        bool hasCandidate
    )
    {
        // Arrange
        var source = new GraphCostReadSourceFixture<int, long>(
            [0, 1, 2],
            [
                new CostTestEdge<int, long>(1, 0, 1, 1),
                new CostTestEdge<int, long>(2, 1, 2, 1),
            ]);

        var options = new GraphQueryOptions
        {
            MaxExaminedTransitions = limit,
            MaxRetainedSearchStates = 1000,
        };

        // Act
        var result = await GraphCostTraversal
            .ForLong(source)
            .ExploreMinimumSignedCostAsync(
                0,
                2,
                options: options,
                direction: GraphTraversalDirection.Forward,
                cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.False(result.IsComplete);
        Assert.Equal(GraphStopReason.TransitionLimit, result.StopReason);
        Assert.Null(result.ProvenResult);
        Assert.Equal(hasCandidate, result.Candidate is not null);

        if (hasCandidate)
        {
            Assert.Equal(2, result.Candidate!.Cost);
            Assert.Equal(2, result.Candidate.Count);
        }

        Assert.Equal(limit, source.LastExecution!.ExaminedTransitions);
        Assert.Equal(0, source.LastExecution.RetainedRecords);
    }
}
