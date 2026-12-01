namespace Doka.Graph.Tests;

public sealed partial class CalendarZoneSnapshotTests
{
    [Fact]
    public void GetAdjustmentRules_Capture_OwnsMetadataIndependentlyOfCallerRuleArray()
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

        var (zone, input) = Custom(boundary, TimeSpan.Zero, TimeSpan.FromMinutes(30), 1);
        var snapshot = CalendarZonePreparation.Capture(zone);
        var original = snapshot.Rules.ToArray();

        // Act
        input[0] = input[1];
        var publicCopy = zone.GetAdjustmentRules();
        publicCopy[0] = publicCopy[^1];

        // Assert
        Assert.Equal(original, snapshot.Rules.ToArray());
        Assert.Equal(1, snapshot.Rules[1].BaseUtcOffsetDeltaTicks);
    }
}
