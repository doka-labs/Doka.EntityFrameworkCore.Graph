namespace Doka.Graph.Tests;

/// <summary>Checks raw calendar activation; native structural row isolation remains unqualified here.</summary>
public sealed class CalendarIsolationTests
{
    [Fact]
    public void Constructor_RawCalendarConstruction_DoesNotActivateZoneLookupOrRulePreparation()
    {
        // Arrange
        const string missingZone = "Calendar-zone-that-does-not-exist";
        GraphRecurrence.Calendar? raw = null;

        // Act
        var failure = Record.Exception(() => raw = new GraphRecurrence.Calendar(
            new GraphCalendarPattern.Daily(0),
            missingZone,
            DateTime.MinValue,
            new GraphCalendarWindow.StartWithDuration(TimeSpan.Zero, TimeSpan.Zero),
            new GraphClockResolution(GraphClockGap.Unspecified, GraphClockFold.Unspecified),
            GraphGeneratedWindowPolicy.Unspecified));

        // Assert
        Assert.Null(failure);
        Assert.Equal(
            missingZone,
            Assert.IsType<GraphRecurrence.Calendar>(raw)
                .TimeZoneId);
    }
}
