namespace Doka.Graph.Tests;

public sealed partial class CalendarOwnershipTests
{
    [Fact]
    public async Task DrainAsync_ForwardGapReplacement_CanRequireUtcOrderingAcrossLaterOriginalDates()
    {
        // Arrange
        var zone = CalendarTestFixtures.Forward28HourJump();
        var anchor = CalendarTestFixtures.Utc(2026, 3, 28, 14);
        var rule = CalendarTestFixtures.Prepare(
            zone,
            anchor,
            new GraphCalendarWindow.StartWithDuration(TimeSpan.FromHours(12), TimeSpan.FromHours(1)),
            gap: GraphClockGap.ShiftForward,
            bounds: new GraphRecurrenceBounds(3, null, null));

        var leftOffset = zone.Zone.GetUtcOffset(CalendarTestFixtures.Utc(2026, 3, 28, 23, 59, 59));
        var rightOffset = zone.Zone.GetUtcOffset(CalendarTestFixtures.Utc(2026, 3, 29));

        // Act
        var result = await CalendarTestFixtures.DrainAsync(
            rule,
            CalendarTestFixtures.Range(CalendarTestFixtures.Utc(2026, 3, 28), CalendarTestFixtures.Utc(2026, 4, 2)),
            cuts: null,
            batchSize: 1,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(TimeSpan.FromHours(-14), leftOffset);
        Assert.Equal(TimeSpan.FromHours(14), rightOffset);
        Assert.Equal(CalendarTestFixtures.Local(2026, 3, 28), rule.AnchorLocalDate);
        Assert.Equal(
            new[]
            {
                CalendarTestFixtures.Range(
                    CalendarTestFixtures.Utc(2026, 3, 29, 2),
                    CalendarTestFixtures.Utc(2026, 3, 29, 3)),
                CalendarTestFixtures.Range(
                    CalendarTestFixtures.Utc(2026, 3, 29, 22),
                    CalendarTestFixtures.Utc(2026, 3, 29, 23)),
                CalendarTestFixtures.Range(
                    CalendarTestFixtures.Utc(2026, 3, 30, 2),
                    CalendarTestFixtures.Utc(2026, 3, 30, 3)),
            },
            result.Ranges);

        Assert.True(result.Coverage.IsComplete);
        Assert.Equal(0, result.Retained);
    }
}
