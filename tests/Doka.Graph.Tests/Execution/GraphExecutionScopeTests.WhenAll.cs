namespace Doka.Graph.Tests;

public sealed partial class GraphExecutionScopeTests
{
    [Fact]
    public async Task WhenAll_ConcurrentDifferentSizeReservations_CannotShareInsufficientCapacity()
    {
        // Arrange
        var scope = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 4 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        // Act
        var errors = await Task.WhenAll(
            Task.Run(() => Record.Exception(() => scope.Retain(2)), TestContext.Current.CancellationToken),
            Task.Run(() => Record.Exception(() => scope.Retain(3)), TestContext.Current.CancellationToken));

        // Assert
        Assert.NotEqual(errors[0] is null, errors[1] is null);
        Assert.Equal(
            errors[0] is null
                ? 2L
                : 3L,
            scope.RetainedRecords);

        var rejected = Assert.IsType<GraphBudgetExceededException>(errors[0] ?? errors[1]);
        Assert.Equal(GraphBudgetKind.RetainedSearchStates, rejected.Budget);
    }
}
