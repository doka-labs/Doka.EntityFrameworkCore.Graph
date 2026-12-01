namespace Doka.Graph.Tests;

public sealed partial class CalendarZoneCaptureTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Dispose_Disposal_RetiresNativeAndPreparedStorageOnceAndClosesSnapshotAccess(
        bool disabled
    )
    {
        // Arrange
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 64 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var capture = CalendarZonePreparation.Capture(
            Zone(
                disabled
                    ? "disabled"
                    : "seasonal"),
            execution);

        var retained = execution.RetainedRecords;

        // Act
        capture.Dispose();
        capture.Dispose();
        var failure = Record.Exception(() => capture.Snapshot);

        // Assert
        Assert.Equal(5, retained);
        Assert.Equal(9, execution.PeakRetainedRecords);
        Assert.IsType<ObjectDisposedException>(failure);
        Assert.Equal(0, execution.RetainedRecords);
    }
}
