namespace Doka.Graph.Tests;

public sealed partial class GraphRecurrenceOccurrenceTests
{
    [Fact]
    public async Task DrainAsync_BothFoldPartners_ShareCountButKeepIndependentOriginalDurationOrigins()
    {
        // Arrange
        var day = CalendarTestFixtures.Utc(2026, 10, 25);
        var rule = CalendarTestFixtures.Prepare(
            CalendarTestFixtures.ClockZone(),
            day,
            new GraphCalendarWindow.StartWithDuration(new TimeSpan(2, 15, 0), TimeSpan.FromMinutes(10)),
            fold: GraphClockFold.Both,
            bounds: new GraphRecurrenceBounds(1, null, null));

        var template = GraphDurationContributionTests.Template(
            new GraphDurationSection.Affine(
                new GraphTimeWindow(
                    GraphDurationContributionTests.Utc(0),
                    GraphDurationContributionTests.Utc(TimeSpan.TicksPerHour)),
                TimeSpan.FromTicks(1),
                GraphDurationContributionTests.Utc(0),
                1,
                TimeSpan.TicksPerMinute));

        var source = new GraphRecurringDurationSource(template, rule);

        // Act
        var result = await DurationContributionFixture.DrainAsync(
            source,
            CalendarTestFixtures.Range(day, day.AddDays(1)),
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Collection(
            result.Rows,
            row =>
            {
                Assert.Equal(
                    new BigInteger(
                        day.AddMinutes(15)
                            .Ticks),
                    row.OriginShift);

                Assert.Equal(
                    new BigInteger(
                        day.AddMinutes(15)
                            .Ticks),
                    row.Domain.StartInclusive);
            },
            row =>
            {
                Assert.Equal(
                    new BigInteger(
                        day.AddMinutes(75)
                            .Ticks),
                    row.OriginShift);

                Assert.Equal(
                    new BigInteger(
                        day.AddMinutes(75)
                            .Ticks),
                    row.Domain.StartInclusive);
            });

        Assert.Equal(0, result.Retained);
    }
}
