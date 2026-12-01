namespace Doka.Graph.Tests;

public sealed partial class CalendarBoundsTests
{
    [Fact]
    public async Task CollectAsync_Rb016AdditionalBound_CannotConcealANeededGeneratedWindowFailure()
    {
        // Arrange
        var day = CalendarTestFixtures.Utc(2026, 3, 29);
        var rule = CalendarTestFixtures.Prepare(
            CalendarTestFixtures.ClockZone(),
            day,
            CalendarTestFixtures.Boundaries(2, 30, 3, 15),
            gap: GraphClockGap.ShiftForward,
            bounds: new GraphRecurrenceBounds(1, null, day.AddHours(4)));

        var scope = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 4096 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var cursor = rule.Open(CalendarTestFixtures.Range(day, day.AddDays(1)), scope);

        // Act
        var failure = await Record.ExceptionAsync(async () =>
            await GraphRecurrenceTestFixtures.CollectAsync(
                cursor,
                1,
                cancellationToken: TestContext.Current.CancellationToken));

        await cursor.DisposeAsync();

        // Assert
        Assert.Equal(
            GraphRecurrenceFailureReason.ReversedGeneratedWindow,
            Assert.IsType<GraphRecurrenceException>(failure)
                .Reason);

        Assert.False(cursor.Coverage.IsComplete);
        Assert.Equal(0, scope.RetainedRecords);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(2L)]
    public async Task CollectAsync_OnlyCountHistory_NeedsAnEarlierMissingDayOutsideRequestedCoverage(
        long? count
    )
    {
        // Arrange
        var rule = CalendarTestFixtures.Prepare(
            CalendarTestFixtures.UtcZone(),
            CalendarTestFixtures.Utc(2026, 1, 1),
            CalendarTestFixtures.Boundaries(9, 0, 10, 0),
            new GraphCalendarPattern.Monthly(1, 31, GraphMissingDay.Error),
            bounds: new GraphRecurrenceBounds(count, null, null));

        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 64 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var request = CalendarTestFixtures.Range(
            CalendarTestFixtures.Utc(2026, 3, 1),
            CalendarTestFixtures.Utc(2026, 3, 2));

        var cursor = rule.Open(request, execution);
        GraphTickRange[]? result = null;

        // Act
        var failure = await Record.ExceptionAsync(async () =>
            result = await GraphRecurrenceTestFixtures.CollectAsync(
                cursor,
                1,
                cancellationToken: TestContext.Current.CancellationToken));

        await cursor.DisposeAsync();

        // Assert
        if (count is null)
        {
            Assert.Null(failure);
            Assert.Empty(Assert.IsType<GraphTickRange[]>(result));
            Assert.True(cursor.Coverage.IsComplete);
        }
        else
        {
            Assert.Equal(
                GraphRecurrenceFailureReason.MissingCalendarDay,
                Assert.IsType<GraphRecurrenceException>(failure)
                    .Reason);

            Assert.False(cursor.Coverage.IsComplete);
        }

        Assert.Equal(0, execution.RetainedRecords);
    }

    [Theory]
    [InlineData(9, GraphRecurrenceFailureReason.ReversedGeneratedWindow)]
    [InlineData(10, GraphRecurrenceFailureReason.EmptyGeneratedWindow)]
    public async Task CollectAsync_NoCountPastPositionProof_DoesNotHideANeededNonpositiveSelectedWindow(
        int endHour,
        GraphRecurrenceFailureReason reason
    )
    {
        // Arrange
        var day = CalendarTestFixtures.Utc(2026, 1, 1);
        var rule = CalendarTestFixtures.Prepare(
            CalendarTestFixtures.UtcZone(),
            day,
            CalendarTestFixtures.Boundaries(10, 0, endHour, 0));

        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 64 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var cursor = rule.Open(CalendarTestFixtures.Range(day.AddHours(10), day.AddHours(11)), execution);

        // Act
        var failure = await Record.ExceptionAsync(async () =>
            await GraphRecurrenceTestFixtures.CollectAsync(
                cursor,
                1,
                cancellationToken: TestContext.Current.CancellationToken));

        await cursor.DisposeAsync();

        // Assert
        Assert.Equal(
            reason,
            Assert.IsType<GraphRecurrenceException>(failure)
                .Reason);

        Assert.False(cursor.Coverage.IsComplete);
        Assert.Equal(0, execution.RetainedRecords);
    }
}
