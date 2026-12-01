namespace Doka.Graph.Tests;

public sealed partial class CalendarZoneCaptureTests
{
    [Fact]
    public void Release_Release_PreservesTheOriginalPrimaryAndRemainsIdempotent()
    {
        // Arrange
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 64 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var capture = CalendarZonePreparation.Capture(Zone("seasonal"), execution);
        var primary = new InvalidOperationException("Primary probe.");

        // Act
        var failure = capture.Release(primary);
        var repeated = capture.Release(primary);

        // Assert
        Assert.Same(primary, failure);
        Assert.Same(primary, repeated);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Fact]
    public void Release_IndependentAccountingFailure_KeepsThePrimaryFirstAndDoesNotRetryRetiredOwnership()
    {
        // Arrange
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 64 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var capture = CalendarZonePreparation.Capture(Zone("seasonal"), execution);
        var primary = new InvalidOperationException("Primary probe.");

        // WHY: An independent accounting misuse is an adversarial cleanup failure, not malformed zone data.
        execution.Release(5);

        // Act
        var failure = capture.Release(primary);
        capture.Dispose();

        // Assert
        var combined = Assert.IsType<AggregateException>(failure);
        Assert.Equal(2, combined.InnerExceptions.Count);
        Assert.Same(primary, combined.InnerExceptions[0]);
        Assert.IsType<InvalidOperationException>(combined.InnerExceptions[1]);
        Assert.Equal(0, execution.RetainedRecords);
    }
}
