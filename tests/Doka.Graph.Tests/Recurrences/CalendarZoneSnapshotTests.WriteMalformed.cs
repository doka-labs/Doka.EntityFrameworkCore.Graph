namespace Doka.Graph.Tests;

public sealed partial class CalendarZoneSnapshotTests
{
    [Theory]
    [InlineData("wrong-root-namespace")]
    [InlineData("wrong-member-namespace")]
    [InlineData("unknown-member")]
    [InlineData("duplicate-member")]
    [InlineData("wrong-nesting")]
    [InlineData("missing-fields")]
    [InlineData("wrong-type-namespace")]
    [InlineData("reference")]
    [InlineData("local-kind")]
    [InlineData("invalid-transition-month")]
    [InlineData("invalid-transition-clock")]
    [InlineData("utc-transition-clock")]
    [InlineData("invalid-weekday")]
    [InlineData("raw-order")]
    [InlineData("reversed-rule")]
    public void WriteMalformed_ClosedWriter_RejectsMalformedEventTrees(
        string fault
    )
    {
        // Arrange
        using var writer = new Net10CalendarZoneMetadata.SnapshotWriter(TimeZoneInfo.Utc);

        // Act
        var exception = Assert.Throws<GraphRecurrenceException>(() => WriteMalformed(writer, fault));

        // Assert
        Assert.Equal(GraphRecurrenceFailureReason.UnsupportedZoneSchema, exception.Reason);
    }
}
