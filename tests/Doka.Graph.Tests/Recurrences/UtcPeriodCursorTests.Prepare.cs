namespace Doka.Graph.Tests;

public sealed partial class UtcPeriodCursorTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Prepare_NonpositivePeriod_IsClassifiedBeforeExecution(
        long period
    )
    {
        // Arrange
        var raw = GraphRecurrenceTestFixtures.Rule(0, 1, period);

        // Act
        var error = Record.Exception(() => GraphRecurrencePreparation.Prepare(raw));

        // Assert
        var invalid = Assert.IsType<GraphRecurrenceException>(error);
        Assert.Equal(GraphRecurrenceFailureReason.InvalidPeriod, invalid.Reason);
        Assert.Equal("rule", invalid.ParamName);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Prepare_NonpositiveCount_IsClassifiedBeforeLaterBoundsCanHideIt(
        long count
    )
    {
        // Arrange
        var raw = GraphRecurrenceTestFixtures.Rule(10, 11, 1, count, lastStart: 0);

        // Act
        var error = Record.Exception(() => GraphRecurrencePreparation.Prepare(raw));

        // Assert
        var invalid = Assert.IsType<GraphRecurrenceException>(error);
        Assert.Equal(GraphRecurrenceFailureReason.InvalidOccurrenceCount, invalid.Reason);
        Assert.Equal("count", invalid.ParamName);
    }

    [Theory]
    [InlineData(1, 1, GraphTimeFailureReason.EmptyWindow)]
    [InlineData(2, 1, GraphTimeFailureReason.ReversedWindow)]
    [InlineData(1, 2, GraphTimeFailureReason.CollapsedWindow)]
    public void Prepare_RawWindowValidation_RemainsOwnedByTimePolicy(
        long start,
        long end,
        GraphTimeFailureReason expected
    )
    {
        // Arrange
        var raw = GraphRecurrenceTestFixtures.Rule(start, end, 20);

        // Act
        var error = Record.Exception(() => GraphRecurrencePreparation.Prepare(raw, GraphTimePolicy.Microseconds));

        // Assert
        Assert.Equal(
            expected,
            Assert.IsType<GraphTimeException>(error)
                .Reason);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Prepare_StrictStoredPrecision_RejectsFineBoundsAtTheActualPreparationBoundary(
        bool lastStartBound
    )
    {
        // Arrange
        var raw = lastStartBound
            ? GraphRecurrenceTestFixtures.Rule(0, 10, 3, lastStart: 29)
            : GraphRecurrenceTestFixtures.Rule(0, 10, 3, hardEnd: 29);

        var policy = new GraphTimePolicy(GraphTimePrecision.Microseconds, GraphTimePrecisionLoss.Reject);

        // Act
        var error = Record.Exception(() => GraphRecurrencePreparation.Prepare(raw, policy));

        // Assert
        var failure = Assert.IsType<GraphTimeException>(error);
        Assert.Equal(GraphTimeFailureReason.PrecisionLoss, failure.Reason);
        Assert.Equal(GraphRecurrenceTestFixtures.Utc(29), failure.OriginalValue);
        Assert.Equal(GraphRecurrenceTestFixtures.Utc(20), failure.EffectiveValue);
    }

    [Fact]
    public void Prepare_StoredFieldConverter_RunsOncePerNonUtcFieldAndIsNotRetainedInTheDescriptor()
    {
        // Arrange
        var calls = 0;
        var policy = new GraphTimePolicy(
            inputConverter: value =>
            {
                calls++;

                return new DateTime(value.Ticks + 100, DateTimeKind.Utc);
            });

        var raw = new GraphRecurrence.UtcPeriodic(
            new GraphTimeWindow(new DateTime(1), new DateTime(11)),
            TimeSpan.FromTicks(20),
            new GraphRecurrenceBounds(2, new DateTime(21), new DateTime(31)));

        // Act
        var rule = GraphRecurrencePreparation.Prepare(raw, policy);

        // Assert
        Assert.Equal(4, calls);
        Assert.Equal(GraphRecurrenceTestFixtures.Utc(101), rule.FirstWindow.Start);
        Assert.Equal(GraphRecurrenceTestFixtures.Utc(111), rule.FirstWindow.End);
        Assert.Equal(GraphRecurrenceTestFixtures.Utc(121), rule.Bounds.LastWindowStartUtc);
        Assert.Equal(GraphRecurrenceTestFixtures.Utc(131), rule.Bounds.AvailabilityEndUtc);
    }
}
