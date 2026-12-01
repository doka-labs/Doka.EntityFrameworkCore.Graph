namespace Doka.Graph.Tests;

public sealed partial class CalendarZoneSnapshotTests
{
    [Fact]
    public void ToLocal_ToLocal_UsesActualTickOffsetAndReturnsUnspecified()
    {
        // Arrange
        var boundary = new DateTime(
            2026,
            3,
            29,
            2,
            15,
            0,
            DateTimeKind.Utc).AddTicks(1234);

        var (zone, _) = Custom(boundary, TimeSpan.Zero, TimeSpan.FromMinutes(30), 1);
        var snapshot = CalendarZonePreparation.Capture(zone);
        var utc = new DateTime(
            2026,
            6,
            1,
            0,
            0,
            0,
            DateTimeKind.Utc).AddTicks(5);

        // Act
        var local = snapshot.ToLocal(utc);

        // Assert
        Assert.Equal(utc.Ticks + 30 * TimeSpan.TicksPerMinute + 1, local.Ticks);
        Assert.Equal(DateTimeKind.Unspecified, local.Kind);
    }

    [Theory]
    [InlineData(-1, false)]
    [InlineData(1, true)]
    public void ToLocal_ToLocal_RejectsUnrepresentableImageInsteadOfClamping(
        int hours,
        bool maximum
    )
    {
        // Arrange
        var zone = TimeZoneInfo.CreateCustomTimeZone("Range", TimeSpan.FromHours(hours), "Range", "Range");
        var snapshot = CalendarZonePreparation.Capture(zone);
        var utc = DateTime.SpecifyKind(
            maximum
                ? DateTime.MaxValue
                : DateTime.MinValue,
            DateTimeKind.Utc);

        // Act
        var exception = Assert.Throws<GraphRecurrenceException>(() => snapshot.ToLocal(utc));

        // Assert
        Assert.Equal(GraphRecurrenceFailureReason.ClockRange, exception.Reason);
    }

    [Theory]
    [InlineData(DateTimeKind.Local)]
    [InlineData(DateTimeKind.Unspecified)]
    public void ToLocal_ToLocal_RequiresExplicitUtcInput(
        DateTimeKind kind
    )
    {
        // Arrange
        var snapshot = CalendarZonePreparation.Capture(TimeZoneInfo.Utc);
        var input = new DateTime(
            2026,
            1,
            1,
            0,
            0,
            0,
            kind);

        // Act
        var exception = Assert.Throws<ArgumentException>(() => snapshot.ToLocal(input));

        // Assert
        Assert.Equal("utc", exception.ParamName);
    }
}
