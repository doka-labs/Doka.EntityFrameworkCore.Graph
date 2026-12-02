namespace Doka.Graph.Tests;

public sealed partial class GraphReadOwnershipTests
{
    [Fact]
    public async Task
        CopyObservedBatchAsync_ARealAwaitedProducer_ExposesInputOutputOverlapEvenAfterItsInputBatchWasDisposed()
    {
        // Arrange
        var observations = new GraphExecutionObservations();
        var scope = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 6 },
            observations: observations,
            timeProvider: null,
            cancellationToken: TestContext.Current.CancellationToken);

        // Act
        var output = await CopyObservedBatchAsync(scope, TestContext.Current.CancellationToken);
        var returned = observations.Capture();
        var first = output[0].EdgeKey;
        var second = output[1].EdgeKey;
        var count = output.Count;
        output.Dispose();
        var final = observations.Capture();

        // Assert
        Assert.Equal(2, count);
        Assert.Equal(11, first);
        Assert.Equal(12, second);
        GraphExecutionObservationsTests.AssertLedger(returned, 3, 6);
        Assert.Equal(
            2,
            returned.Role(GraphRetainedRole.ProjectionBatch)
                .AtGlobalPeak);

        Assert.Equal(
            4,
            returned.Role(GraphRetainedRole.ProjectionRow)
                .AtGlobalPeak);

        Assert.Equal(
            4,
            returned.Capacity(GraphObservationStorage.ProjectionSlots)
                .Current);

        Assert.Equal(
            6,
            returned.Capacity(GraphObservationStorage.ProjectionSlots)
                .Peak);

        GraphExecutionObservationsTests.AssertLedger(final, 0, 6);
        Assert.Equal(4, final.Work(GraphObservationMetric.ProjectionRowsCopied));
        Assert.Equal(4, final.Work(GraphObservationMetric.ProjectionRowsCommitted));
        Assert.Equal(4, final.Work(GraphObservationMetric.ProjectionRowsCleared));
        Assert.Equal(6, final.Work(GraphObservationMetric.ProjectionSlotsCleared));
        Assert.Equal(2, final.Work(GraphObservationMetric.BatchCleanups));
        Assert.Equal(
            0,
            final.Capacity(GraphObservationStorage.ProjectionSlots)
                .Current);

        Assert.Equal(
            0,
            final.Role(GraphRetainedRole.Unclassified)
                .Acquired);

        Assert.Equal(6, scope.PeakRetainedRecords);
        Assert.Equal(0, scope.RetainedRecords);
    }
}
