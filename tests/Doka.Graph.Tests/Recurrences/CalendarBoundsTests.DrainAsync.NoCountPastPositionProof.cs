namespace Doka.Graph.Tests;

public sealed partial class CalendarBoundsTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DrainAsync_NoCountPastPositionProof_PreservesLongCarryIn(
        bool elapsedDuration
    )
    {
        // Arrange
        GraphCalendarWindow window = elapsedDuration
            ? new GraphCalendarWindow.StartWithDuration(TimeSpan.FromHours(9), TimeSpan.FromHours(72))
            : CalendarTestFixtures.Boundaries(23, 0, 1, 0, 2);

        var rule = CalendarTestFixtures.Prepare(
            CalendarTestFixtures.UtcZone(),
            CalendarTestFixtures.Utc(2026, 1, 1),
            window,
            new GraphCalendarPattern.Monthly(1, 31, GraphMissingDay.LastDay));

        var request = CalendarTestFixtures.Range(
            CalendarTestFixtures.Utc(2026, 3, 1),
            CalendarTestFixtures.Utc(2026, 3, 1, 2));

        // Act
        var result = await CalendarTestFixtures.DrainAsync(
            rule,
            request,
            cuts: null,
            batchSize: 1,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(request, Assert.Single(result.Ranges));
        Assert.True(result.Coverage.IsComplete);
        Assert.Equal(0, result.Retained);
    }

    [Fact]
    public async Task DrainAsync_NoCountPastPositionProof_PreservesShiftedLaterFoldPartner()
    {
        // Arrange
        var day = CalendarTestFixtures.Utc(2026, 7, 1);
        var zone = CalendarZonePreparation.Capture(
            CalendarReferenceOracle.Steps(
                day.Ticks + 100,
                day.Ticks + 125,
                0,
                10,
                -10));

        var rule = CalendarTestFixtures.Prepare(
            zone,
            day,
            new GraphCalendarWindow.StartWithDuration(TimeSpan.FromTicks(105), TimeSpan.FromTicks(1)),
            gap: GraphClockGap.ShiftForward,
            fold: GraphClockFold.Both);

        var request = new GraphTickRange(day.Ticks + 120, day.Ticks + 126);

        // Act
        var result = await CalendarTestFixtures.DrainAsync(
            rule,
            request,
            cuts: null,
            batchSize: 1,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        // WHY: Literal images leave [100,110) empty; shifting105 to115 yields inverses105 and125.
        // The later partner ends at126, beyond nominal106-minus-minOffset116.
        Assert.Equal(new GraphTickRange(day.Ticks + 125, day.Ticks + 126), Assert.Single(result.Ranges));
        Assert.True(result.Coverage.IsComplete);
        Assert.Equal(0, result.Retained);
    }
}
