namespace Doka.Graph.Tests;

public sealed partial class GraphExecutionScopeTests
{
    [Fact]
    public void CreateBudgetExceededException_OwnedCapacityError_DoesNotRecheckCancellationOrRequireAnEmptyBudget()
    {
        // Arrange
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var limits = new GraphQueryOptions { MaxRetainedSearchStates = 2 };
        var execution = new GraphExecutionScope(limits, cancellation.Token);
        execution.Retain(1);
        cancellation.Cancel();

        // Act
        var failure = execution.CreateBudgetExceededException(GraphBudgetKind.RetainedSearchStates);
        var owned = execution.IsOwnedBudgetFailure(failure);
        var remaining = execution.RemainingRetainedRecords;
        execution.Release(1);

        // Assert
        Assert.True(owned);
        Assert.Same(execution, failure.ExecutionOwner);
        Assert.Same(limits, failure.EffectiveLimits);
        Assert.Equal(GraphBudgetKind.RetainedSearchStates, failure.Budget);
        Assert.Equal(1, remaining);
        Assert.Equal(0, execution.RetainedRecords);
    }
}
