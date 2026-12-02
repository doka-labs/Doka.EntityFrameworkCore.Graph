namespace Doka.Graph.Tests;

public sealed partial class CalendarZoneSnapshotTests
{
    [Theory]
    [InlineData("BaseUtcOffset", "PT0S")]
    [InlineData("DaylightDelta", "-PT30M")]
    [InlineData("BaseUtcOffsetDelta", "PT0.0000001S")]
    public void WriteRaw_ClosedWriter_AcceptsCanonicalRawTokensOnlyForQualifiedDurationFields(
        string field,
        string token
    )
    {
        // Arrange
        using var writer = new Net10CalendarZoneMetadata.SnapshotWriter(TimeZoneInfo.Utc);
        BeginDurationField(writer, field);

        // Act
        var exception = Record.Exception(() =>
        {
            // WHY: Record.Exception completes this callback before writer is disposed.
            // ReSharper disable once AccessToDisposedClosure
            writer.WriteRaw(token);

            // WHY: Record.Exception completes this callback before writer is disposed.
            // ReSharper disable once AccessToDisposedClosure
            writer.WriteEndElement();
        });

        // Assert
        Assert.Null(exception);
    }

    [Theory]
    [InlineData("Id", "UTC")]
    [InlineData("SupportsDaylightSavingTime", "false")]
    [InlineData("BaseUtcOffset", "PT0S<Id>UTC</Id>")]
    [InlineData("BaseUtcOffset", "PT0S&amp;")]
    [InlineData("BaseUtcOffset", "not-a-duration")]
    [InlineData("BaseUtcOffset", "P0D")]
    [InlineData("BaseUtcOffset", " PT0S")]
    public void WriteRaw_ClosedWriter_RejectsRawTokensOutsideTheExactDurationDialect(
        string field,
        string token
    )
    {
        // Arrange
        using var writer = new Net10CalendarZoneMetadata.SnapshotWriter(TimeZoneInfo.Utc);
        writer.WriteStartElement(null, "TimeZoneInfo", ContractNamespace);
        StartMember(writer, field);

        // Act
        var exception = Assert.Throws<GraphRecurrenceException>(() => writer.WriteRaw(token));

        // Assert
        Assert.Equal(GraphRecurrenceFailureReason.UnsupportedZoneSchema, exception.Reason);
    }

    [Fact]
    public void WriteRaw_ClosedWriter_RejectsRawAttributeText()
    {
        // Arrange
        using var writer = new Net10CalendarZoneMetadata.SnapshotWriter(TimeZoneInfo.Utc);
        writer.WriteStartElement(null, "TimeZoneInfo", ContractNamespace);
        writer.WriteStartElement(null, "Id", string.Empty);
        writer.WriteStartAttribute("i", "type", InstanceNamespace);

        // Act
        var exception = Assert.Throws<GraphRecurrenceException>(() => writer.WriteRaw("x:string"));

        // Assert
        Assert.Equal(GraphRecurrenceFailureReason.UnsupportedZoneSchema, exception.Reason);
    }

    [Fact]
    public void WriteRaw_ClosedWriter_RejectsASecondRawDurationToken()
    {
        // Arrange
        using var writer = new Net10CalendarZoneMetadata.SnapshotWriter(TimeZoneInfo.Utc);
        BeginDurationField(writer, "BaseUtcOffset");
        writer.WriteRaw("PT0S");

        // Act
        var exception = Assert.Throws<GraphRecurrenceException>(() => writer.WriteRaw("PT0S"));

        // Assert
        Assert.Equal(GraphRecurrenceFailureReason.UnsupportedZoneSchema, exception.Reason);
    }
}
