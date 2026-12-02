namespace Doka.Graph.Tests;

public sealed partial class CalendarCountTests
{
    [Fact]
    public async Task ReadNextAsync_Rc008MixedSelectedPartnerError_CannotPublishAPartialSourceOccurrence()
    {
        // Arrange
        var day = CalendarTestFixtures.Utc(2026, 7, 1);
        var rule = CalendarTestFixtures.Prepare(
            MixedPartnerZone(day),
            day,
            new GraphCalendarWindow.LocalBoundaries(
                TimeSpan.FromTicks(100),
                TimeSpan.FromTicks(110),
                0,
                GraphBoundaryPairing.Corresponding),
            fold: GraphClockFold.Both,
            bounds: new GraphRecurrenceBounds(1, null, null));

        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 64 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var cursor = rule.Open(CalendarTestFixtures.Range(day, day.AddDays(3)), execution);
        GraphWindowBatch? batch = null;

        // Act
        var failure = await Record.ExceptionAsync(async () =>
            batch = await cursor.ReadNextAsync(1, TestContext.Current.CancellationToken));

        await cursor.DisposeAsync();

        // Assert
        Assert.Null(batch);
        Assert.Equal(
            GraphRecurrenceFailureReason.ReversedGeneratedWindow,
            Assert.IsType<GraphRecurrenceException>(failure)
                .Reason);

        Assert.False(cursor.Coverage.IsComplete);
        Assert.Equal(0, execution.RetainedRecords);
    }
}
