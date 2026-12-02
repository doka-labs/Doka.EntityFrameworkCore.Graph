namespace Doka.Graph.Tests;

public sealed partial class CalendarPatternTests
{
    [Theory]
    [InlineData(0, 1, 1)]
    [InlineData(32, 1, 1)]
    [InlineData(1, 0, 1)]
    [InlineData(1, 13, 1)]
    [InlineData(1, 1, 0)]
    [InlineData(1, 1, -1)]
    public void Rule_Md010InvalidDayMonthOrInterval_IsAConfigurationError(
        int day,
        int month,
        int interval
    )
    {
        // Arrange
        var pattern = new GraphCalendarPattern.Yearly(interval, month, day, GraphMissingDay.Skip);

        // Act
        var failure = Record.Exception(() => Rule(pattern, CalendarTestFixtures.Utc(2026, 1, 1)));

        // Assert
        Assert.Equal(
            GraphRecurrenceFailureReason.InvalidCalendarPattern,
            Assert.IsType<GraphRecurrenceException>(failure)
                .Reason);
    }
}
