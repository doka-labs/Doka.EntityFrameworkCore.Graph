namespace Doka.Graph.Tests;

public sealed partial class GraphReadOwnershipTests
{
    [Fact]
    public async Task ReachableAsync_ExactMode_ThrowsForTheSameIncompleteSet()
    {
        // Arrange
        var source = GraphTraversalTests.Chain();
        var traversal = new GraphTraversal<string, int, int>(source);
        var options = new GraphQueryOptions { MaxRetainedSearchStates = 8 };

        // Act
        var failure = await Record.ExceptionAsync(async () =>
            await traversal.ReachableAsync(
                0,
                options: options,
                direction: GraphTraversalDirection.Forward,
                includeAnchor: false,
                outputPredicate: null,
                cancellationToken: TestContext.Current.CancellationToken));

        // Assert
        Assert.IsType<GraphBudgetExceededException>(failure);
        Assert.Equal(0, source.LastExecution!.RetainedRecords);
        Assert.Equal(0, source.LiveCursors);
    }
}
