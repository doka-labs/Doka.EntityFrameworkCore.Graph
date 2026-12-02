namespace Doka.Graph.Tests;

public sealed partial class GraphReadOwnershipTests
{
    [Fact]
    public void Append_ActualFailedProjection_CompensatesItsPendingRoleExactlyOnceWithoutACommittedRow()
    {
        // Arrange
        var observations = new GraphExecutionObservations();
        var scope = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 2 },
            observations: observations,
            timeProvider: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var batch = new GraphEdgeBatch<string, int>(scope, 4);

        // Act
        // WHY: Record.Exception completes this callback before batch is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var error = Record.Exception(() => batch.Append(null!, 1, EdgeKind.Directed));
        var compensated = observations.Capture();
        batch.Dispose();
        var final = observations.Capture();

        // Assert
        Assert.IsType<ArgumentNullException>(error);
        GraphExecutionObservationsTests.AssertLedger(compensated, 1, 2);
        Assert.Equal(
            1,
            compensated.Role(GraphRetainedRole.ProjectionRow)
                .Acquired);

        Assert.Equal(
            1,
            compensated.Role(GraphRetainedRole.ProjectionRow)
                .Released);

        Assert.Equal(1, compensated.Work(GraphObservationMetric.Compensations));
        Assert.Equal(0, compensated.Work(GraphObservationMetric.ProjectionRowsCommitted));
        GraphExecutionObservationsTests.AssertLedger(final, 0, 2);
        Assert.Equal(
            1,
            final.Role(GraphRetainedRole.ProjectionRow)
                .Released);

        Assert.Equal(4, final.Work(GraphObservationMetric.ProjectionSlotsCleared));
        Assert.Equal(0, final.Work(GraphObservationMetric.ProjectionRowsCleared));
        Assert.Equal(0, scope.RetainedRecords);
    }

    [Fact]
    public void Append_Batch_ReservesBeforeConstructingAnInvalidProjection()
    {
        // Arrange
        var scope = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 1 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var batch = new GraphEdgeBatch<string, int>(scope, 1);

        // Act
        // WHY: Record.Exception completes this callback before batch is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var failure = Record.Exception(() => batch.Append(null!, 1, EdgeKind.Directed));
        var retainedBeforeDispose = scope.RetainedRecords;
        var countBeforeDispose = batch.Count;
        batch.Dispose();

        // Assert
        Assert.Equal(
            GraphBudgetKind.RetainedSearchStates,
            Assert.IsType<GraphBudgetExceededException>(failure)
                .Budget);

        Assert.Equal(1, retainedBeforeDispose);
        Assert.Equal(0, countBeforeDispose);
        Assert.Equal(0, scope.RetainedRecords);
    }

    [Fact]
    public void Append_FailedProjectionConstruction_ReturnsItsReservation()
    {
        // Arrange
        var scope = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 2 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var batch = new GraphEdgeBatch<string, int>(scope, 1);

        // Act
        // WHY: Record.Exception completes this callback before batch is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var failure = Record.Exception(() => batch.Append(null!, 1, EdgeKind.Directed));
        var retainedBeforeDispose = scope.RetainedRecords;
        var countBeforeDispose = batch.Count;
        batch.Dispose();

        // Assert
        Assert.IsType<ArgumentNullException>(failure);
        Assert.Equal(1, retainedBeforeDispose);
        Assert.Equal(0, countBeforeDispose);
        Assert.Equal(0, scope.RetainedRecords);
    }
}
