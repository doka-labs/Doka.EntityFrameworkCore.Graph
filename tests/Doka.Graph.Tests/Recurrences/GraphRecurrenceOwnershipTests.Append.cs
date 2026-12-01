namespace Doka.Graph.Tests;

public sealed partial class GraphRecurrenceOwnershipTests
{
    [Fact]
    public void Append_InvalidBatchAppend_CompensatesReservationAndRetainsItsAdministrationOnly()
    {
        // Arrange
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 4 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var batch = new GraphWindowBatch(execution, 1);

        // Act
        // WHY: Record.Exception completes this callback before batch is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var error = Record.Exception(() => batch.Append(2, 1));
        var afterFailure = execution.RetainedRecords;
        var committed = batch.Count;
        batch.Dispose();

        // Assert
        Assert.IsType<ArgumentOutOfRangeException>(error);
        Assert.Equal(1, afterFailure);
        Assert.Equal(0, committed);
        Assert.Equal(0, execution.RetainedRecords);
    }
}
