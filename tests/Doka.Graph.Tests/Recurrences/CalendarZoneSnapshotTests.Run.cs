namespace Doka.Graph.Tests;

public sealed partial class CalendarZoneSnapshotTests
{
    [Fact]
    public async Task Run_Concurrent_CapturesHaveIndependentImmutableMetadata()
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
        var captures = new Task<CalendarZoneSnapshot>[8];

        // Act
        for (var index = 0; index < captures.Length; index++)
        {
            captures[index] = Task.Run(() => CalendarZonePreparation.Capture(zone));
        }

        var snapshots = await Task.WhenAll(captures);

        // Assert
        for (var index = 0; index < snapshots.Length; index++)
        {
            Assert.Equal(
                boundary,
                snapshots[index]
                    .Rules[1].DateStart);

            Assert.Equal(
                1,
                snapshots[index]
                    .Rules[1].BaseUtcOffsetDeltaTicks);

            if (index is not 0)
            {
                Assert.NotSame(snapshots[0], snapshots[index]);
                Assert.Equal(
                    snapshots[0]
                        .Rules
                        .ToArray(),
                    snapshots[index]
                        .Rules
                        .ToArray());
            }
        }
    }
}
