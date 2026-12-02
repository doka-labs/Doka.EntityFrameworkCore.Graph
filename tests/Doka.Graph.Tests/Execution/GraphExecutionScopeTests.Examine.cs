namespace Doka.Graph.Tests;

public sealed partial class GraphExecutionScopeTests
{
    [Fact]
    public void Examine_SeparateSubphases_ConsumeTheSameTransitionBudget()
    {
        // Arrange
        var scope = new GraphExecutionScope(
            new GraphQueryOptions { MaxExaminedTransitions = 4 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        // Act
        Examine(scope, 2);
        Examine(scope, 2);
        var error = Record.Exception(() => Examine(scope, 1));

        // Assert
        Assert.Equal(4, scope.ExaminedTransitions);
        Assert.IsType<GraphBudgetExceededException>(error);
    }
}
