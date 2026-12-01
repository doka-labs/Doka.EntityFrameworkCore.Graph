namespace Doka.Graph.Tests;

public sealed partial class CalendarPatternTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    [InlineData(9)]
    [InlineData(10)]
    [InlineData(11)]
    [InlineData(12)]
    [InlineData(13)]
    [InlineData(14)]
    public void Prepare_EveryMalformedPatternFamily_HasTheExactDefinitionFailure(
        int form
    )
    {
        // Arrange
        GraphCalendarPattern pattern = form switch
        {
            0 => new GraphCalendarPattern.Daily(0),
            1 => new GraphCalendarPattern.Daily(-1),
            2 => new GraphCalendarPattern.Weekly(0, DayOfWeek.Monday),
            3 => new GraphCalendarPattern.Weekly(-1, DayOfWeek.Monday),
            4 => new GraphCalendarPattern.Weekly(1, (DayOfWeek)(-1)),
            5 => new GraphCalendarPattern.Weekly(1, (DayOfWeek)7),
            6 => new GraphCalendarPattern.Monthly(0, 1, GraphMissingDay.Skip),
            7 => new GraphCalendarPattern.Monthly(-1, 1, GraphMissingDay.Skip),
            8 => new GraphCalendarPattern.Monthly(1, 0, GraphMissingDay.Skip),
            9 => new GraphCalendarPattern.Monthly(1, 32, GraphMissingDay.Skip),
            10 => new GraphCalendarPattern.Monthly(1, 31, GraphMissingDay.Unspecified),
            11 => new GraphCalendarPattern.Monthly(1, 31, (GraphMissingDay)99),
            12 => new GraphCalendarPattern.Yearly(1, 2, 29, GraphMissingDay.Unspecified),
            13 => new GraphCalendarPattern.Yearly(1, 2, 29, (GraphMissingDay)99),
            _ => new UnknownPattern(),
        };

        var raw = CalendarTestFixtures.Raw() with { Pattern = pattern };

        // Act
        var failure = Record.Exception(() => GraphRecurrencePreparation.Prepare(raw, CalendarTestFixtures.UtcZone()));

        // Assert
        Assert.Equal(
            GraphRecurrenceFailureReason.InvalidCalendarPattern,
            Assert.IsType<GraphRecurrenceException>(failure)
                .Reason);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Prepare_NativeLowercaseUtcLookup_BindsTheResolvedCanonicalIdentity(
        bool suppliedSnapshot
    )
    {
        // Arrange
        var raw = new GraphRecurrence.Calendar(
            new GraphCalendarPattern.Daily(1),
            "utc",
            CalendarTestFixtures.Utc(2026, 1, 1),
            CalendarTestFixtures.Boundaries(9, 0, 10, 0),
            new GraphClockResolution(GraphClockGap.Error, GraphClockFold.Earlier),
            GraphGeneratedWindowPolicy.Error);

        // Act
        var prepared = suppliedSnapshot
            ? CalendarRecurrencePreparation.Prepare(raw, CalendarTestFixtures.UtcZone())
            : CalendarRecurrencePreparation.Prepare(raw);

        // Assert
        Assert.Equal("UTC", prepared.Zone.Id);
        Assert.Equal(CalendarTestFixtures.Local(2026, 1, 1), prepared.AnchorLocalDate);
    }

    [Fact]
    public void Prepare_ExplicitDifferentSnapshot_CannotMasqueradeAsTheDeclaredZone()
    {
        // Arrange
        var raw = new GraphRecurrence.Calendar(
            new GraphCalendarPattern.Daily(1),
            "Calendar-other-zone",
            CalendarTestFixtures.Utc(2026, 1, 1),
            CalendarTestFixtures.Boundaries(9, 0, 10, 0),
            new GraphClockResolution(GraphClockGap.Error, GraphClockFold.Earlier),
            GraphGeneratedWindowPolicy.Error);

        // Act
        var failure = Record.Exception(() => GraphRecurrencePreparation.Prepare(raw, CalendarTestFixtures.UtcZone()));

        // Assert
        Assert.Equal(
            GraphRecurrenceFailureReason.UnsupportedClockMap,
            Assert.IsType<GraphRecurrenceException>(failure)
                .Reason);
    }
}
