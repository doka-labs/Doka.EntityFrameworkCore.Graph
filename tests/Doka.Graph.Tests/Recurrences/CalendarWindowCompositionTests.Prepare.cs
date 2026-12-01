namespace Doka.Graph.Tests;

public sealed partial class CalendarWindowCompositionTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Prepare_Cw013ZeroTraversalDuration_DoesNotImplyZeroAvailabilityDuration(
        long ticks
    )
    {
        // Arrange
        var window = new GraphCalendarWindow.StartWithDuration(TimeSpan.Zero, TimeSpan.FromTicks(ticks));

        // Act
        var failure = Record.Exception(() => CalendarTestFixtures.Prepare(
            CalendarTestFixtures.UtcZone(),
            CalendarTestFixtures.Utc(2026, 1, 1),
            window));

        // Assert
        Assert.Equal(
            GraphRecurrenceFailureReason.InvalidCalendarWindow,
            Assert.IsType<GraphRecurrenceException>(failure)
                .Reason);
    }

    [Fact]
    public void Prepare_BothBoundaries_RequireTheirExplicitPairing()
    {
        // Arrange
        var window = CalendarTestFixtures.Boundaries(2, 15, 2, 45);

        // Act
        var failure = Record.Exception(() => CalendarTestFixtures.Prepare(
            CalendarTestFixtures.UtcZone(),
            CalendarTestFixtures.Utc(2026, 1, 1),
            window,
            fold: GraphClockFold.Both));

        // Assert
        Assert.Equal(
            GraphRecurrenceFailureReason.InvalidClockPolicy,
            Assert.IsType<GraphRecurrenceException>(failure)
                .Reason);
    }

    [Fact]
    public void Prepare_Cp009MissingRequiredWindow_CannotReachOuterPairing()
    {
        // Arrange
        // WHY: Both TimeSpan boundaries are mandatory constructor arguments. A missing required
        // window is the runtime-representable incomplete form; pairing cannot manufacture it.
        var raw = new GraphRecurrence.Calendar(
            new GraphCalendarPattern.Daily(1),
            "UTC",
            CalendarTestFixtures.Utc(2026, 1, 1),
            null!,
            new GraphClockResolution(GraphClockGap.Error, GraphClockFold.Both),
            GraphGeneratedWindowPolicy.Error);

        // Act
        var failure = Record.Exception(() => GraphRecurrencePreparation.Prepare(raw, CalendarTestFixtures.UtcZone()));

        // Assert
        Assert.IsType<ArgumentNullException>(failure);
    }
}
