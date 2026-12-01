namespace Doka.Graph.Tests;

public sealed partial class CalendarZoneSnapshotTests
{
    [Fact]
    public void WriteQualifiedUtc_ClosedWriter_AcceptsTheCompleteQualifiedUtcEventTree()
    {
        // Arrange
        using var writer = new Net10CalendarZoneMetadata.SnapshotWriter(TimeZoneInfo.Utc);

        // Act
        WriteQualifiedUtc(writer);
        var snapshot = writer.Complete(TimeZoneInfo.Utc);

        // Assert
        Assert.Same(TimeZoneInfo.Utc, snapshot.Zone);
        Assert.Empty(snapshot.Rules.ToArray());
        Assert.Equal(new long[] { 0 }, snapshot.Offsets.ToArray());
    }
}
