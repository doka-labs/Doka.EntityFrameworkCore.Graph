namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphScalarValueCodecTests
{
    /// <summary>Roundtrips every closed scalar case with its exact runtime value and type.</summary>
    /// <param name="caseId">The serializable identity of the scalar value variant.</param>
    [Theory]
    [MemberData(nameof(Scalars))]
    public void Write_ClosedScalar_RoundtripPreservesExactValueAndType(
        ScalarCase caseId
    )
    {
        // Arrange
        var value = CreateScalarValue(caseId);
        var bytes = new ArrayBufferWriter<byte>();

        // Act
        using (var writer = new Utf8JsonWriter(bytes))
        {
            GraphScalarValueCodec.Write(writer, value);
        }

        using var document = JsonDocument.Parse(bytes.WrittenMemory);
        var result = GraphScalarValueCodec.Read(document.RootElement);

        // Assert
        Assert.Equal(value?.GetType(), result?.GetType());

        if (value is float single)
        {
            Assert.Equal(BitConverter.SingleToInt32Bits(single), BitConverter.SingleToInt32Bits((float)result!));
        }
        else if (value is double number)
        {
            Assert.Equal(BitConverter.DoubleToInt64Bits(number), BitConverter.DoubleToInt64Bits((double)result!));
        }
        else if (value is DateTime dateTime)
        {
            Assert.Equal(dateTime.Ticks, ((DateTime)result!).Ticks);
            Assert.Equal(dateTime.Kind, ((DateTime)result).Kind);
        }
        else
        {
            Assert.Equal(value, result);
        }
    }

    [Theory]
    [InlineData("[\"i64\",\"9223372036854775808\"]")]
    [InlineData("[\"decimal\",\"79228162514264337593543950336\"]")]
    [InlineData("[\"i64\",1]")]
    [InlineData("[\"System.Object\",\"payload\"]")]
    [InlineData("[\"null\",\"payload\"]")]
    [InlineData("[\"bool\",true,0]")]
    [InlineData("[\"datetime\",\"638000000000000000/3\"]")]
    [InlineData("[\"bytes\",\"invalid!\"]")]
    public void Read_ClosedScalar_RejectsUnknownTagsShapesAndOutOfRangeValues(
        string json
    )
    {
        // Arrange
        using var document = JsonDocument.Parse(json);

        // Act
        // WHY: Record.Exception invokes this callback synchronously before the captured resource is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var failure = Record.Exception(() => GraphScalarValueCodec.Read(document.RootElement));

        // Assert
        Assert.IsType<FormatException>(failure);
    }

    [Fact]
    public void Clone_ClosedScalar_RejectsUnmappedClrObject()
    {
        // Arrange
        var value = new { Value = 42 };

        // Act
        var failure = Record.Exception(() => GraphScalarValueCodec.Clone(value));

        // Assert
        Assert.IsType<FormatException>(failure);
    }
}
