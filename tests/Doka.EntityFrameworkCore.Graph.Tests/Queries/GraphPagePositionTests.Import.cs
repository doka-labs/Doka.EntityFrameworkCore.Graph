namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphPagePositionTests
{
    [Fact]
    public void Import_Position_RoundtripOwnsHiddenValuesAndExportBytes()
    {
        // Arrange
        byte[] binary = [1, 2, 3];
        var position = new GraphPagePosition("query:order", ["Alex", long.MaxValue, decimal.MaxValue, binary, null]);
        binary[0] = 99;
        var first = position.Export();
        var imported = GraphPagePosition.Import(
            first,
            "query:order",
            [typeof(string), typeof(long), typeof(decimal), typeof(byte[]), typeof(string)]);

        first[0] = 0;

        // Act
        var result = GraphPagePosition.Import(
            imported.Export(),
            "query:order",
            [typeof(string), typeof(long), typeof(decimal), typeof(byte[]), typeof(string)]);

        // Assert
        Assert.Equal("Alex", result.Values[0]);
        Assert.Equal(long.MaxValue, result.Values[1]);
        Assert.Equal(decimal.MaxValue, result.Values[2]);
        Assert.Equal(new byte[] { 1, 2, 3 }, Assert.IsType<byte[]>(result.Values[3]));
        Assert.Null(result.Values[4]);
    }

    [Theory]
    [InlineData("[\"doka-graph-position\",2,\"query:order\",[]]")]
    [InlineData("[\"doka-graph-position\",1,\"other:order\",[]]")]
    [InlineData("[\"doka-graph-position\",1,\"query:order\",[[\"string\",\"wrong\"]]]")]
    [InlineData("[\"doka-graph-position\",1,\"query:order\",[]]")]
    [InlineData("[\"doka-graph-position\",1,\"query:order\",[[\"i64\",\"1\"],[\"i64\",\"2\"]]]")]
    [InlineData("[\"doka-graph-position\",1,\"query:order\",[[\"null\",null]]]")]
    public void Import_Import_RejectsIncompatibleEnvelopesAndOrderComponents(
        string json
    )
    {
        // Arrange
        var bytes = Encoding.UTF8.GetBytes(json);

        // Act
        var failure = Record.Exception(() => GraphPagePosition.Import(bytes, "query:order", [typeof(long)]));

        // Assert
        Assert.IsType<FormatException>(failure);
    }

    [Fact]
    public void Import_Import_RejectsOversizedInputBeforeParsing()
    {
        // Arrange
        var bytes = new byte[GraphPagePosition.MaximumEncodedBytes + 1];

        // Act
        var failure = Record.Exception(() => GraphPagePosition.Import(bytes, "query", []));

        // Assert
        Assert.IsType<FormatException>(failure);
    }
}
