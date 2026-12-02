namespace Doka.Graph.Tests;

public sealed partial class GraphCostReadOwnershipTests
{
    [Fact]
    public void Append_ProjectionCapacity_IsAcquiredBeforeAnInvalidCompleteRowCanBeConstructed()
    {
        // Arrange
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 1 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var batch = new GraphCostEdgeBatch<string, int, long>(execution, 1);

        // Act
        // WHY: Record.Exception completes this callback before batch is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var error = Record.Exception(() => batch.Append(null!, 1, EdgeKind.Directed, 1));
        batch.Dispose();

        // Assert
        Assert.IsType<GraphBudgetExceededException>(error);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Fact]
    public void Append_FailedProjectionConstruction_CompensatesItsReservationAndRejectsUseAfterDispose()
    {
        // Arrange
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 10 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var batch = new GraphCostEdgeBatch<string, int, long>(execution, 1);

        // Act
        // WHY: Record.Exception completes this callback before batch is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var error = Record.Exception(() => batch.Append(null!, 1, EdgeKind.Directed, 1));
        var afterFailure = execution.RetainedRecords;
        batch.Dispose();
        var afterDispose = Record.Exception(() => _ = batch.Count);

        // Assert
        Assert.IsType<ArgumentNullException>(error);
        Assert.Equal(1, afterFailure);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.IsType<ObjectDisposedException>(afterDispose);
    }
}
