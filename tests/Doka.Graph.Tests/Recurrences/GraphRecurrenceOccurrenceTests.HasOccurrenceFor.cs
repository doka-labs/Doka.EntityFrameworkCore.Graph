namespace Doka.Graph.Tests;

public sealed partial class GraphRecurrenceOccurrenceTests
{
    [Theory]
    [InlineData(false, 2, null)]
    [InlineData(true, 4, 3L)]
    public void HasOccurrenceFor_CalendarPositions_DoNotInventGlobalCountAfterAnUncountedSeek(
        bool counted,
        long position,
        long? countReceipt
    )
    {
        // Arrange
        var anchor = CalendarTestFixtures.Utc(2026, 1, 1);
        var day = CalendarTestFixtures.Utc(
            2026,
            counted
                ? 5
                : 3,
            31);

        var rule = CalendarTestFixtures.Prepare(
            CalendarTestFixtures.UtcZone(),
            anchor,
            CalendarTestFixtures.Boundaries(9, 0, 10, 0),
            new GraphCalendarPattern.Monthly(1, 31, GraphMissingDay.Skip),
            bounds: new GraphRecurrenceBounds(
                counted
                    ? 3
                    : null,
                null,
                null));

        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 128 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var selector = new CalendarOccurrenceCursor(rule, CalendarTestFixtures.Range(day, day.AddDays(1)), execution);

        // Act
        var hasNext = selector.HasOccurrenceFor(TestContext.Current.CancellationToken);
        execution.Retain(1);
        var row = selector.ReadOccurrenceFor(TestContext.Current.CancellationToken);
        execution.Release(1);
        selector.Dispose();

        // Assert
        Assert.True(hasNext);
        Assert.Equal(position, row.Position);
        Assert.Equal(
            countReceipt,
            row.ValidOccurrenceNumber);

        Assert.Equal(
            (Int128)day.AddHours(9)
                .Ticks,
            row.OriginalStart);

        Assert.Equal(0, execution.RetainedRecords);
    }
}
