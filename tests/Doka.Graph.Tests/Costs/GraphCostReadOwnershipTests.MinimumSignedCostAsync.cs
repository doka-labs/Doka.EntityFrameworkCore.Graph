namespace Doka.Graph.Tests;

public sealed partial class GraphCostReadOwnershipTests
{
    [Theory]
    [InlineData(false, 0)]
    [InlineData(false, 1)]
    [InlineData(false, 8)]
    [InlineData(true, 0)]
    [InlineData(true, 1)]
    [InlineData(true, 8)]
    public async Task MinimumSignedCostAsync_ActualRetainedAcquisitionExhaustion_ThrowsAndCleansForExactCostQueries(
        bool allowNegative,
        long limit
    )
    {
        // Arrange
        var source = new GraphCostReadSourceFixture<int, long>(
            [0, 1],
            [new CostTestEdge<int, long>(1, 0, 1, 1)]);

        var traversal = GraphCostTraversal.ForLong(source);
        var options = new GraphQueryOptions { MaxRetainedSearchStates = limit };

        // Act
        var error = await Record.ExceptionAsync(async () =>
        {
            if (allowNegative)
            {
                await traversal.MinimumSignedCostAsync(
                    0,
                    1,
                    options: options,
                    direction: GraphTraversalDirection.Forward,
                    cancellationToken: TestContext.Current.CancellationToken);
            }
            else
            {
                await traversal.MinimumCostAsync(
                    0,
                    1,
                    options: options,
                    direction: GraphTraversalDirection.Forward,
                    cancellationToken: TestContext.Current.CancellationToken);
            }
        });

        // Assert
        var budget = Assert.IsType<GraphBudgetExceededException>(error);
        Assert.Equal(GraphBudgetKind.RetainedSearchStates, budget.Budget);
        Assert.Equal(0, source.LastExecution!.RetainedRecords);
        Assert.Equal(0, source.LiveCursors);
        Assert.False(source.ReaderOpen);
    }
}
