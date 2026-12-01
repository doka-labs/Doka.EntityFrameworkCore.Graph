namespace Doka.Graph.Tests;

public sealed partial class CalendarWindowCompositionTests
{
    [Theory]
    [InlineData(
        "CW001",
        90,
        210,
        -1,
        GraphClockGap.Error,
        30,
        90)]
    [InlineData(
        "CW002",
        90,
        0,
        120,
        GraphClockGap.Error,
        30,
        150)]
    [InlineData(
        "CW004",
        150,
        0,
        45,
        GraphClockGap.ShiftForward,
        90,
        135)]
    [InlineData(
        "CW005",
        150,
        195,
        -1,
        GraphClockGap.FirstValidAfter,
        60,
        75)]
    [InlineData(
        "CW006",
        150,
        0,
        45,
        GraphClockGap.FirstValidAfter,
        60,
        105)]
    [InlineData(
        "CW008",
        105,
        135,
        -1,
        GraphClockGap.ShiftForward,
        45,
        75)]
    [InlineData(
        "CW010",
        105,
        0,
        30,
        GraphClockGap.Error,
        45,
        75)]
    public void Compose_PositiveGapWindows_KeepTheDeclaredForm(
        string caseId,
        int startMinutes,
        int endMinutes,
        int durationMinutes,
        GraphClockGap gap,
        int expectedStart,
        int expectedEnd
    )
    {
        // Arrange
        var zone = CalendarTestFixtures.ClockZone();
        GraphCalendarWindow window = durationMinutes < 0
            ? new GraphCalendarWindow.LocalBoundaries(
                TimeSpan.FromMinutes(startMinutes),
                TimeSpan.FromMinutes(endMinutes),
                0)
            : new GraphCalendarWindow.StartWithDuration(
                TimeSpan.FromMinutes(startMinutes),
                TimeSpan.FromMinutes(durationMinutes));

        var rule = CalendarTestFixtures.Prepare(zone, CalendarTestFixtures.Utc(2026, 3, 29), window, gap: gap);
        var midnight = CalendarTestFixtures.Utc(2026, 3, 29);

        // Act
        var result = CalendarTestFixtures.Compose(rule, CalendarTestFixtures.Local(2026, 3, 29));

        // Assert
        Assert.NotEmpty(caseId);
        Assert.Equal(
            CalendarTestFixtures.Range(midnight.AddMinutes(expectedStart), midnight.AddMinutes(expectedEnd)),
            Assert.Single(result));
    }

    [Fact]
    public void Compose_Cw009Explicit_EndDayOffsetCrossesTheDateBoundary()
    {
        // Arrange
        var rule = CalendarTestFixtures.Prepare(
            CalendarTestFixtures.ClockZone(),
            CalendarTestFixtures.Utc(2026, 3, 28),
            CalendarTestFixtures.Boundaries(23, 0, 3, 0, 1));

        // Act
        var result = CalendarTestFixtures.Compose(rule, CalendarTestFixtures.Local(2026, 3, 28));

        // Assert
        Assert.Equal(
            CalendarTestFixtures.Range(
                CalendarTestFixtures.Utc(2026, 3, 28, 22),
                CalendarTestFixtures.Utc(2026, 3, 29, 1)),
            Assert.Single(result));
    }

    [Theory]
    [InlineData(false, 150, 195)]
    [InlineData(false, 105, 150)]
    [InlineData(true, 150, 45)]
    public void Compose_Cw011GapOmission_OmitsTheWholeSelectedOccurrence(
        bool duration,
        int start,
        int endOrDuration
    )
    {
        // Arrange
        GraphCalendarWindow window = duration
            ? new GraphCalendarWindow.StartWithDuration(
                TimeSpan.FromMinutes(start),
                TimeSpan.FromMinutes(endOrDuration))
            : new GraphCalendarWindow.LocalBoundaries(
                TimeSpan.FromMinutes(start),
                TimeSpan.FromMinutes(endOrDuration),
                0);

        var rule = CalendarTestFixtures.Prepare(
            CalendarTestFixtures.ClockZone(),
            CalendarTestFixtures.Utc(2026, 3, 29),
            window,
            gap: GraphClockGap.SkipOccurrence);

        // Act
        var result = CalendarTestFixtures.Compose(rule, CalendarTestFixtures.Local(2026, 3, 29));

        // Assert
        Assert.Empty(result);
    }

    [Theory]
    [InlineData(false, 150, 195)]
    [InlineData(false, 105, 150)]
    [InlineData(true, 150, 45)]
    public void Compose_Cw012GapFailure_RemainsAResolutionFailure(
        bool duration,
        int start,
        int endOrDuration
    )
    {
        // Arrange
        GraphCalendarWindow window = duration
            ? new GraphCalendarWindow.StartWithDuration(
                TimeSpan.FromMinutes(start),
                TimeSpan.FromMinutes(endOrDuration))
            : new GraphCalendarWindow.LocalBoundaries(
                TimeSpan.FromMinutes(start),
                TimeSpan.FromMinutes(endOrDuration),
                0);

        var rule = CalendarTestFixtures.Prepare(
            CalendarTestFixtures.ClockZone(),
            CalendarTestFixtures.Utc(2026, 3, 29),
            window);

        // Act
        var failure = Record.Exception(() => CalendarTestFixtures.Compose(
            rule,
            CalendarTestFixtures.Local(2026, 3, 29)));

        // Assert
        Assert.Equal(
            GraphRecurrenceFailureReason.NonexistentLocalTime,
            Assert.IsType<GraphRecurrenceException>(failure)
                .Reason);
    }

    [Theory]
    [InlineData("CP007", GraphClockFold.Both, 135, 2, 15, 75)]
    [InlineData("CF007", GraphClockFold.Both, 150, 2, 30, 90)]
    [InlineData("EarlierDuration", GraphClockFold.Earlier, 135, 1, 15, 15)]
    [InlineData("LaterDuration", GraphClockFold.Later, 135, 1, 75, 75)]
    public void Compose_Duration_FormUsesEachChosenFoldStartWithoutAPairing(
        string caseId,
        GraphClockFold fold,
        int localStart,
        int count,
        int firstStart,
        int lastStart
    )
    {
        // Arrange
        var midnight = CalendarTestFixtures.Utc(2026, 10, 25);
        var rule = CalendarTestFixtures.Prepare(
            CalendarTestFixtures.ClockZone(),
            midnight,
            new GraphCalendarWindow.StartWithDuration(TimeSpan.FromMinutes(localStart), TimeSpan.FromMinutes(20)),
            fold: fold);

        // Act
        var result = CalendarTestFixtures.Compose(rule, CalendarTestFixtures.Local(2026, 10, 25));

        // Assert
        Assert.NotEmpty(caseId);
        Assert.Equal(count, result.Length);
        Assert.Equal(
            CalendarTestFixtures.Range(
                midnight.AddMinutes(firstStart),
                midnight.AddMinutes(firstStart + 20)),
            result[0]);

        Assert.Equal(
            CalendarTestFixtures.Range(
                midnight.AddMinutes(lastStart),
                midnight.AddMinutes(lastStart + 20)),
            result[^1]);
    }
}
