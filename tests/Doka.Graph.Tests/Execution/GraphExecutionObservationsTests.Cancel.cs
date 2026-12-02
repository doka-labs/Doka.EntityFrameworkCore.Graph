namespace Doka.Graph.Tests;

public sealed partial class GraphExecutionObservationsTests
{
    [Fact]
    public void Cancel_CanceledExecution_StillClearsARealBatchAndItsGroupedObservedOwnership()
    {
        // Arrange
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var observations = new GraphExecutionObservations();
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 2 },
            observations: observations,
            timeProvider: null,
            cancellationToken: cancellation.Token);

        var batch = new GraphEdgeBatch<int, int>(execution, 3);
        batch.Append(1, 11, EdgeKind.Directed);

        // Act
        cancellation.Cancel();
        var error = Record.Exception(batch.Dispose);
        var snapshot = observations.Capture();

        // Assert
        Assert.Null(error);
        Assert.True(execution.CancellationToken.IsCancellationRequested);
        AssertLedger(snapshot, 0, 2);
        Assert.Equal(
            1,
            snapshot.Role(GraphRetainedRole.ProjectionBatch)
                .Released);

        Assert.Equal(
            1,
            snapshot.Role(GraphRetainedRole.ProjectionRow)
                .Released);

        Assert.Equal(1, snapshot.Work(GraphObservationMetric.BatchCleanups));
        Assert.Equal(3, snapshot.Work(GraphObservationMetric.ProjectionSlotsCleared));
        Assert.Equal(
            0,
            snapshot.Capacity(GraphObservationStorage.ProjectionSlots)
                .Current);

        Assert.Equal(0, execution.RetainedRecords);
    }
}
