namespace Doka.Graph.Tests;

public sealed partial class CalendarPatternTests
{
    [Fact]
    public void Read_Md004Month_EndReplacementKeepsOriginalDay()
    {
        // Arrange
        var cursor = new CalendarPatternCursor(
            Rule(
                new GraphCalendarPattern.Monthly(1, 31, GraphMissingDay.LastDay),
                CalendarTestFixtures.Utc(2026, 1, 1)),
            0);

        // Act
        var dates = Read(cursor, 4);

        // Assert
        Assert.Equal(
            [
                CalendarTestFixtures.Local(2026, 1, 31), CalendarTestFixtures.Local(2026, 2, 28),
                CalendarTestFixtures.Local(2026, 3, 31), CalendarTestFixtures.Local(2026, 4, 30),
            ],
            dates);
    }

    [Fact]
    public void Read_Md005LeapFebruary_UsesItsActualLastDay()
    {
        // Arrange
        var cursor = new CalendarPatternCursor(
            Rule(
                new GraphCalendarPattern.Monthly(1, 31, GraphMissingDay.LastDay),
                CalendarTestFixtures.Utc(2024, 2, 1)),
            0);

        // Act
        var dates = Read(cursor, 1);

        // Assert
        Assert.Equal(CalendarTestFixtures.Local(2024, 2, 29), Assert.Single(dates));
    }

    [Theory]
    [InlineData(GraphMissingDay.Skip)]
    [InlineData(GraphMissingDay.LastDay)]
    [InlineData(GraphMissingDay.Error)]
    public void Read_Md006ExistingDay_IsNeverReplaced(
        GraphMissingDay policy
    )
    {
        // Arrange
        var cursor = new CalendarPatternCursor(
            Rule(
                new GraphCalendarPattern.Monthly(1, 15, policy),
                CalendarTestFixtures.Utc(2026, 2, 1)),
            0);

        // Act
        var dates = Read(cursor, 1);

        // Assert
        Assert.Equal(CalendarTestFixtures.Local(2026, 2, 15), Assert.Single(dates));
    }

    [Fact]
    public void Read_Md008YearlyReplacement_ReturnsToLeapDay()
    {
        // Arrange
        var cursor = new CalendarPatternCursor(
            Rule(
                new GraphCalendarPattern.Yearly(1, 2, 29, GraphMissingDay.LastDay),
                CalendarTestFixtures.Utc(2024, 1, 1)),
            0);

        // Act
        var dates = Read(cursor, 5);

        // Assert
        Assert.Equal(CalendarTestFixtures.Local(2024, 2, 29), dates[0]);
        Assert.Equal(CalendarTestFixtures.Local(2025, 2, 28), dates[1]);
        Assert.Equal(CalendarTestFixtures.Local(2028, 2, 29), dates[4]);
    }

    [Fact]
    public void Read_Md009OmittedMonth_DoesNotMoveThePhase()
    {
        // Arrange
        var cursor = new CalendarPatternCursor(
            Rule(
                new GraphCalendarPattern.Monthly(1, 31, GraphMissingDay.Skip),
                CalendarTestFixtures.Utc(2026, 1, 1)),
            0);

        // Act
        var dates = Read(cursor, 3);

        // Assert
        Assert.Equal(
            [CalendarTestFixtures.Local(2026, 1, 31), null, CalendarTestFixtures.Local(2026, 3, 31)],
            dates);
    }

    [Fact]
    public void Read_DailyWeeklyAndOriginalMonthIntervals_HaveLiteralPhases()
    {
        // Arrange
        var anchor = CalendarTestFixtures.Utc(2026, 1, 7, 18);
        var daily = new CalendarPatternCursor(Rule(new GraphCalendarPattern.Daily(2), anchor), 0);
        var weekly = new CalendarPatternCursor(Rule(new GraphCalendarPattern.Weekly(2, DayOfWeek.Monday), anchor), 0);
        var monthly = new CalendarPatternCursor(
            Rule(
                new GraphCalendarPattern.Monthly(2, 31, GraphMissingDay.LastDay),
                anchor),
            0);

        // Act
        var days = Read(daily, 3);
        var weeks = Read(weekly, 3);
        var months = Read(monthly, 3);

        // Assert
        Assert.Equal(
            [
                CalendarTestFixtures.Local(2026, 1, 7), CalendarTestFixtures.Local(2026, 1, 9),
                CalendarTestFixtures.Local(2026, 1, 11),
            ],
            days);

        Assert.Equal(
            [
                CalendarTestFixtures.Local(2026, 1, 12), CalendarTestFixtures.Local(2026, 1, 26),
                CalendarTestFixtures.Local(2026, 2, 9),
            ],
            weeks);

        Assert.Equal(
            [
                CalendarTestFixtures.Local(2026, 1, 31), CalendarTestFixtures.Local(2026, 3, 31),
                CalendarTestFixtures.Local(2026, 5, 31),
            ],
            months);
    }

    [Fact]
    public void Read_PreAnchorYearlyDate_DoesNotEvaluateItsMissingDayError()
    {
        // Arrange
        var cursor = new CalendarPatternCursor(
            Rule(
                new GraphCalendarPattern.Yearly(1, 2, 29, GraphMissingDay.Error),
                CalendarTestFixtures.Utc(2025, 3, 1)),
            0);

        // Act
        var dates = Read(cursor, 1);

        // Assert
        Assert.Null(Assert.Single(dates));
    }
}
