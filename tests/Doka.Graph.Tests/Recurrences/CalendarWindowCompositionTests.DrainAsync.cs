namespace Doka.Graph.Tests;

public sealed partial class CalendarWindowCompositionTests
{
    [Theory]
    [InlineData("CP001", GraphBoundaryPairing.Outer, 135, 165, 15, 105)]
    [InlineData("CP003", GraphBoundaryPairing.Corresponding, 105, 150, -15, 90)]
    [InlineData("CP004", GraphBoundaryPairing.Corresponding, 150, 195, 30, 135)]
    [InlineData("CP005", GraphBoundaryPairing.Corresponding, 90, 210, -30, 150)]
    [InlineData("CP005", GraphBoundaryPairing.Outer, 90, 210, -30, 150)]
    public async Task DrainAsync_FoldPairing_ProducesTheDeclaredContinuousUnion(
        string caseId,
        GraphBoundaryPairing pairing,
        int localStart,
        int localEnd,
        int expectedStart,
        int expectedEnd
    )
    {
        // Arrange
        var midnight = CalendarTestFixtures.Utc(2026, 10, 25);
        var rule = CalendarTestFixtures.Prepare(
            CalendarTestFixtures.ClockZone(),
            midnight,
            new GraphCalendarWindow.LocalBoundaries(
                TimeSpan.FromMinutes(localStart),
                TimeSpan.FromMinutes(localEnd),
                0,
                pairing),
            fold: GraphClockFold.Both,
            bounds: new GraphRecurrenceBounds(1, null, null));

        // Act
        var result = await CalendarTestFixtures.DrainAsync(
            rule,
            CalendarTestFixtures.Range(midnight.AddDays(-1), midnight.AddDays(1)),
            cuts: null,
            batchSize: 1,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.NotEmpty(caseId);
        Assert.Equal(
            CalendarTestFixtures.Range(midnight.AddMinutes(expectedStart), midnight.AddMinutes(expectedEnd)),
            Assert.Single(result.Ranges));

        Assert.Equal(0, result.Retained);
    }

    [Theory]
    [InlineData("CP002")]
    [InlineData("CP008")]
    public async Task DrainAsync_CorrespondingFold_DoesNotConstructAnInvalidCrossPair(
        string caseId
    )
    {
        // Arrange
        var midnight = CalendarTestFixtures.Utc(2026, 10, 25);
        var rule = CalendarTestFixtures.Prepare(
            CalendarTestFixtures.ClockZone(),
            midnight,
            CalendarTestFixtures.Boundaries(2, 15, 2, 45, pairing: GraphBoundaryPairing.Corresponding),
            fold: GraphClockFold.Both,
            bounds: new GraphRecurrenceBounds(1, null, null));

        // Act
        var result = await CalendarTestFixtures.DrainAsync(
            rule,
            CalendarTestFixtures.Range(midnight, midnight.AddDays(1)),
            cuts: null,
            batchSize: 1,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.NotEmpty(caseId);
        Assert.Equal(
            new[]
            {
                CalendarTestFixtures.Range(midnight.AddMinutes(15), midnight.AddMinutes(45)),
                CalendarTestFixtures.Range(midnight.AddMinutes(75), midnight.AddMinutes(105)),
            },
            result.Ranges);
    }
}
