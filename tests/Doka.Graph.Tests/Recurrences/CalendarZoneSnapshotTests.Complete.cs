namespace Doka.Graph.Tests;

public sealed partial class CalendarZoneSnapshotTests
{
    [Fact]
    public void Complete_ClosedWriter_RejectsPublicationBeforeRootCompletes()
    {
        // Arrange
        using var writer = new Net10CalendarZoneMetadata.SnapshotWriter(TimeZoneInfo.Utc);

        // Act
        var exception = Assert.Throws<GraphRecurrenceException>(() => writer.Complete(TimeZoneInfo.Utc));

        // Assert
        Assert.Equal(GraphRecurrenceFailureReason.UnsupportedZoneSchema, exception.Reason);
    }

    [Fact]
    public void Complete_ClosedWriter_RefusesASecondPublication()
    {
        // Arrange
        using var writer = new Net10CalendarZoneMetadata.SnapshotWriter(TimeZoneInfo.Utc);
        WriteQualifiedUtc(writer);
        var snapshot = writer.Complete(TimeZoneInfo.Utc);

        // Act
        var exception = Assert.Throws<GraphRecurrenceException>(() => writer.Complete(TimeZoneInfo.Utc));

        // Assert
        Assert.Equal(GraphRecurrenceFailureReason.UnsupportedZoneSchema, exception.Reason);
        Assert.Equal(new long[] { 0 }, snapshot.Offsets.ToArray());
    }
}
