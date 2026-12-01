namespace Doka.Graph.Tests;

public sealed partial class CalendarPatternTests
{
    [Theory]
    [InlineData(GraphMissingDay.Skip, 0)]
    [InlineData(GraphMissingDay.LastDay, 28)]
    [InlineData(GraphMissingDay.Error, -1)]
    public void TryReadDate_MD001MD002MD003FebruaryMissingDay_HasOnlyTheExplicitResponse(
        GraphMissingDay policy,
        int expectedDay
    )
    {
        // Arrange
        var rule = Rule(new GraphCalendarPattern.Monthly(1, 31, policy), CalendarTestFixtures.Utc(2026, 2, 1));
        var cursor = new CalendarPatternCursor(rule, 0);

        // Act
        DateTime? actual = null;
        var failure = Record.Exception(() => cursor.TryReadDate(out actual));

        // Assert
        if (expectedDay < 0)
        {
            Assert.Equal(
                GraphRecurrenceFailureReason.MissingCalendarDay,
                Assert.IsType<GraphRecurrenceException>(failure)
                    .Reason);
        }
        else
        {
            Assert.Null(failure);
            Assert.Equal(
                expectedDay == 0
                    ? null
                    : CalendarTestFixtures.Local(2026, 2, expectedDay),
                actual);
        }
    }

    [Theory]
    [InlineData(GraphMissingDay.Skip, 0)]
    [InlineData(GraphMissingDay.LastDay, 28)]
    [InlineData(GraphMissingDay.Error, -1)]
    public void TryReadDate_Md007YearlyLeapDay_UsesTheSameMissingDayAuthority(
        GraphMissingDay policy,
        int expectedDay
    )
    {
        // Arrange
        var cursor = new CalendarPatternCursor(
            Rule(
                new GraphCalendarPattern.Yearly(1, 2, 29, policy),
                CalendarTestFixtures.Utc(2025, 1, 1)),
            0);

        // Act
        DateTime? actual = null;
        var failure = Record.Exception(() => cursor.TryReadDate(out actual));

        // Assert
        if (expectedDay < 0)
        {
            Assert.Equal(
                GraphRecurrenceFailureReason.MissingCalendarDay,
                Assert.IsType<GraphRecurrenceException>(failure)
                    .Reason);
        }
        else
        {
            Assert.Null(failure);
            Assert.Equal(
                expectedDay == 0
                    ? null
                    : CalendarTestFixtures.Local(2025, 2, expectedDay),
                actual);
        }
    }
}
