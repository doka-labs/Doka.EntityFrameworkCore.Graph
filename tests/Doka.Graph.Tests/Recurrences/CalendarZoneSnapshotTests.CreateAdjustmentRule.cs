namespace Doka.Graph.Tests;

public sealed partial class CalendarZoneSnapshotTests
{
    [Fact]
    public void CreateAdjustmentRule_DisabledDaylightCustomZone_CannotChangeCapturedClockMapThroughCallerArray()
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

        var (_, input) = Custom(boundary, TimeSpan.Zero, TimeSpan.FromMinutes(30), 1);
        var zone = TimeZoneInfo.CreateCustomTimeZone(
            "Disabled",
            TimeSpan.Zero,
            "Disabled",
            "Standard",
            "Daylight",
            input,
            disableDaylightSavingTime: true);

        var snapshot = CalendarZonePreparation.Capture(zone);
        var utc = new DateTime(
            2026,
            6,
            1,
            0,
            0,
            0,
            DateTimeKind.Utc);

        var expectedTicks = utc.Ticks + 30 * TimeSpan.TicksPerMinute + 1;

        // Act
        input[1] = TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(
            boundary,
            DateTime.MaxValue.Date,
            TimeSpan.FromMinutes(30),
            input[1].DaylightTransitionStart,
            input[1].DaylightTransitionEnd,
            TimeSpan.FromTicks(17));

        var actual = snapshot.ToLocal(utc);

        // Assert
        Assert.Equal(expectedTicks, actual.Ticks);
        Assert.Equal(1, snapshot.Rules[1].BaseUtcOffsetDeltaTicks);
        Assert.False(snapshot.Zone.SupportsDaylightSavingTime);
        Assert.NotSame(zone, snapshot.Zone);
        Assert.Equal(zone.Id, snapshot.Id);
        Assert.Equal(zone.BaseUtcOffset, snapshot.Zone.BaseUtcOffset);
        Assert.Equal(zone.DisplayName, snapshot.Zone.DisplayName);
        Assert.Equal(zone.StandardName, snapshot.Zone.StandardName);
        Assert.Equal(zone.DaylightName, snapshot.Zone.DaylightName);
    }
}
