namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphNodeIndexKeyOrderTests
{
    /// <summary>Rejects unknown collations and leaves SQLite BINARY conditional until its encoding is proved.</summary>
    [Fact]
    public void Inspect_UnknownTextOrder_NeverUsesClrDefault()
    {
        // Arrange
        using var connection = new SqliteConnection("Data Source=:memory:");
        using var context = Create(connection);
        var unknown = Key<string>(context, [nameof(OrderRow.Text)], [[]], "host_custom");
        var binary = Key<string>(context, [nameof(OrderRow.Text)], [[]], "BINARY");

        // Act
        var unknownSupport = GraphNodeIndexKeyOrder.Inspect(unknown, GraphNodeIndexNullOrder.First, Sqlite);
        var binarySupport = GraphNodeIndexKeyOrder.Inspect(binary, GraphNodeIndexNullOrder.First, Sqlite);
        var failure = Record.Exception(() => GraphNodeIndexKeyOrder.Create<string>(
            unknown,
            false,
            GraphNodeIndexNullOrder.First,
            Sqlite));

        // Assert
        Assert.Equal(GraphSupportStatus.Unsupported, unknownSupport.Status);
        Assert.Equal(
            "NodeIndexNativeTextOrderUnsupported",
            Assert.Single(unknownSupport.Requirements)
                .Code);

        Assert.Equal(GraphSupportStatus.Conditional, binarySupport.Status);
        Assert.Equal(
            "NodeIndexTextEncodingRequired",
            Assert.Single(binarySupport.Requirements)
                .Code);

        Assert.IsType<GraphQueryException>(failure);
    }
}
