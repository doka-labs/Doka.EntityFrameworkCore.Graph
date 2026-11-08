using System.Buffers;
using System.Text.Json;

namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed class GraphScalarValueCodecTests
{
    public static IEnumerable<object?[]> Scalars()
    {
        yield return [null];
        yield return [true];
        yield return [sbyte.MinValue];
        yield return [byte.MaxValue];
        yield return [short.MinValue];
        yield return [ushort.MaxValue];
        yield return [int.MinValue];
        yield return [uint.MaxValue];
        yield return [long.MinValue];
        yield return [long.MaxValue];
        yield return [ulong.MaxValue];
        yield return [decimal.MinValue];
        yield return [decimal.MaxValue];
        yield return [0.0000000000000000000000000001m];
        yield return [float.MinValue];
        yield return [BitConverter.Int32BitsToSingle(unchecked((int)0xffc01234))];
        yield return [double.MaxValue];
        yield return [BitConverter.Int64BitsToDouble(unchecked((long)0xfff8000012345678))];
        yield return ["\0\u03bb\ud83d\ude80\\\""];
        yield return ['\ud800'];
        yield return [Guid.Parse("00112233-4455-6677-8899-aabbccddeeff")];
        yield return
        [
            new byte[]
            {
                0,
                1,
                127,
                128,
                255,
            },
        ];

        yield return [new DateTime(638000000000000007, DateTimeKind.Utc)];
        yield return [new DateTime(638000000000000007, DateTimeKind.Local)];
        yield return [new DateTimeOffset(638000000000000007, TimeSpan.FromMinutes(345))];
        yield return [DateOnly.MaxValue];
        yield return [TimeOnly.MaxValue];
        yield return [TimeSpan.MinValue];
    }

    [Theory]
    [MemberData(nameof(Scalars))]
    public void ClosedScalarRoundtripPreservesExactValueAndType(
        object? value
    )
    {
        // Arrange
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
    public void ClosedScalarRejectsUnknownTagsShapesAndOutOfRangeValues(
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
    public void ClosedScalarRejectsUnmappedClrObject()
    {
        // Arrange
        var value = new { Value = 42 };

        // Act
        var failure = Record.Exception(() => GraphScalarValueCodec.Clone(value));

        // Assert
        Assert.IsType<FormatException>(failure);
    }
}
