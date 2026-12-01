namespace Doka.Graph.Tests;

public sealed partial class GraphExecutionScopeTests
{
    [Fact]
    public void TryAcquire_AFailedCounterReservation_PreservesThePreviousValueAtLongMaxValue()
    {
        // Arrange
        var counter = new GraphBudgetCounter(long.MaxValue);

        // Act
        var initial = counter.TryAcquire(long.MaxValue - 1);
        var overflowAttempt = counter.TryAcquire(2);
        var afterFailure = counter.Consumed;
        var finalUnit = counter.TryAcquire(1);
        var beyondLimit = counter.TryAcquire(1);

        // Assert
        Assert.True(initial);
        Assert.False(overflowAttempt);
        Assert.Equal(long.MaxValue - 1, afterFailure);
        Assert.True(finalUnit);
        Assert.False(beyondLimit);
        Assert.Equal(long.MaxValue, counter.Consumed);
    }

    [Theory]
    [InlineData(null, 2L, true, null)]
    [InlineData(0L, 1L, false, 0L)]
    [InlineData(1L, 1L, true, 0L)]
    [InlineData(long.MaxValue, long.MaxValue - 1L, true, 1L)]
    public void TryAcquire_RemainingCapacity_PreservesAbsentZeroAndExtremeBounds(
        long? limit,
        long requested,
        bool expectedAcquired,
        long? expectedRemaining
    )
    {
        // Arrange
        var counter = new GraphBudgetCounter(limit);

        // Act
        var acquired = counter.TryAcquire(requested);
        var remaining = counter.Remaining;

        // Assert
        Assert.Equal(expectedAcquired, acquired);
        Assert.Equal(expectedRemaining, remaining);
    }

    [Theory]
    [InlineData(null, 0L, true, null, null)]
    [InlineData(null, long.MaxValue, true, null, null)]
    [InlineData(0L, 0L, true, 0L, 0L)]
    [InlineData(0L, 1L, false, null, 0L)]
    [InlineData(3L, 2L, true, 2L, 2L)]
    [InlineData(3L, 4L, false, null, 0L)]
    [InlineData(long.MaxValue, long.MaxValue, true, long.MaxValue, long.MaxValue)]
    public void TryAcquire_CapturedCounterResultAndLegacyWrapper_AgreeAtUnmeasuredZeroAndExactBounds(
        long? limit,
        long count,
        bool expectedSuccess,
        long? expectedResult,
        long? expectedConsumed
    )
    {
        // Arrange
        var captured = new GraphBudgetCounter(limit);
        var legacy = new GraphBudgetCounter(limit);

        // Act
        var success = captured.TryAcquire(count, out var resultingCount);
        var oldSuccess = legacy.TryAcquire(count);

        // Assert
        Assert.Equal(expectedSuccess, success);
        Assert.Equal(expectedSuccess, oldSuccess);
        Assert.Equal(expectedResult, resultingCount);
        Assert.Equal(expectedConsumed, captured.Consumed);
        Assert.Equal(expectedConsumed, legacy.Consumed);
    }

    [Fact]
    public void TryAcquire_CapturedAcquisitionResult_SurvivesAnIndependentOwnersLaterRelease()
    {
        // Arrange
        var counter = new GraphBudgetCounter(8);
        Assert.True(counter.TryAcquire(5));

        // Act
        var acquired = counter.TryAcquire(3, out var committed);
        counter.Release(5);
        var current = counter.Consumed;
        var zero = counter.TryAcquire(0, out var zeroResult);
        counter.Release(3);

        // Assert
        Assert.True(acquired);
        Assert.Equal(8, committed);
        Assert.Equal(3, current);
        Assert.True(zero);
        Assert.Equal(3, zeroResult);
        Assert.Equal(8, committed);
        Assert.Equal(0, counter.Consumed);
    }

    [Fact]
    public void TryAcquire_FailedCapturedAcquisition_CannotWrapOrReportACommittedCount()
    {
        // Arrange
        var counter = new GraphBudgetCounter(long.MaxValue);
        Assert.True(counter.TryAcquire(long.MaxValue - 1, out var initial));

        // Act
        var overflow = counter.TryAcquire(2, out var failed);
        var final = counter.TryAcquire(1, out var atLimit);
        var excess = counter.TryAcquire(1, out var beyond);

        // Assert
        Assert.Equal(long.MaxValue - 1, initial);
        Assert.False(overflow);
        Assert.Null(failed);
        Assert.True(final);
        Assert.Equal(long.MaxValue, atLimit);
        Assert.False(excess);
        Assert.Null(beyond);
        Assert.Equal(long.MaxValue, counter.Consumed);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TryAcquire_NegativeCapturedCounts_AreRejectedWithoutChangingMeasurement(
        bool measured
    )
    {
        // Arrange
        var counter = new GraphBudgetCounter(
            measured
                ? 3
                : null);

        // Act
        var error = Record.Exception(() => counter.TryAcquire(-1, out _));

        // Assert
        Assert.IsType<ArgumentOutOfRangeException>(error);
        Assert.Equal(
            measured
                ? 0L
                : null,
            counter.Consumed);
    }
}
