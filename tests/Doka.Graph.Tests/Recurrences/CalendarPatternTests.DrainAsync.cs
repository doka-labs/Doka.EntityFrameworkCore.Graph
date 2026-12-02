namespace Doka.Graph.Tests;

public sealed partial class CalendarPatternTests
{
    [Fact]
    public async Task DrainAsync_Anchor_UsesLocalDateAndAllowsAnEarlierSameDateClock()
    {
        // Arrange
        var rule = Rule(new GraphCalendarPattern.Daily(1), CalendarTestFixtures.Utc(2026, 1, 1, 18));

        // Act
        var result = await CalendarTestFixtures.DrainAsync(
            rule,
            CalendarTestFixtures.Range(CalendarTestFixtures.Utc(2026, 1, 1), CalendarTestFixtures.Utc(2026, 1, 2)),
            cuts: null,
            batchSize: 1,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(
            CalendarTestFixtures.Range(
                CalendarTestFixtures.Utc(2026, 1, 1, 9),
                CalendarTestFixtures.Utc(2026, 1, 1, 10)),
            Assert.Single(result.Ranges));
    }

    [Fact]
    public async Task DrainAsync_OffsetAnchor_UsesTheActualLocalDateRatherThanTheUtcDate()
    {
        // Arrange
        var zone = TimeZoneInfo.CreateCustomTimeZone(
            "Calendar-fixed-plus2",
            TimeSpan.FromHours(2),
            "Calendar fixed plus2",
            "Calendar fixed plus2");

        var snapshot = new CalendarZoneSnapshot(
            zone,
            TimeSpan.FromHours(2)
                .Ticks,
            []);

        var rule = CalendarTestFixtures.Prepare(
            snapshot,
            CalendarTestFixtures.Utc(2026, 1, 1, 23, 30),
            CalendarTestFixtures.Boundaries(9, 0, 10, 0),
            bounds: new GraphRecurrenceBounds(1, null, null));

        // Act
        var result = await CalendarTestFixtures.DrainAsync(
            rule,
            CalendarTestFixtures.Range(CalendarTestFixtures.Utc(2026, 1, 1), CalendarTestFixtures.Utc(2026, 1, 3)),
            cuts: null,
            batchSize: 1,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(CalendarTestFixtures.Local(2026, 1, 2), rule.AnchorLocalDate);
        Assert.Equal(
            CalendarTestFixtures.Range(
                CalendarTestFixtures.Utc(2026, 1, 2, 7),
                CalendarTestFixtures.Utc(2026, 1, 2, 8)),
            Assert.Single(result.Ranges));
    }
}
