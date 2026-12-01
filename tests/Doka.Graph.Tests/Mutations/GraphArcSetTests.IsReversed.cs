namespace Doka.Graph.Tests;

public sealed partial class GraphArcSetTests
{
    [Theory]
    [InlineData(EdgeKind.Directed, false, -1)]
    [InlineData(EdgeKind.Directed, false, 1)]
    [InlineData(EdgeKind.Directed, false, int.MaxValue)]
    [InlineData(EdgeKind.Undirected, false, -1)]
    [InlineData(EdgeKind.Undirected, false, 2)]
    [InlineData(EdgeKind.Undirected, false, int.MaxValue)]
    [InlineData(EdgeKind.Undirected, true, 1)]
    public void IsReversed_CreatedSet_RejectsIndicesOutsideItsCompleteCount(
        EdgeKind edgeKind,
        bool isSelf,
        int index
    )
    {
        // Arrange
        var rules = new GraphRules(GraphKind.Mixed, allowSelfLoops: true);
        var arcs = GraphArcSet.Create(rules, edgeKind, isSelf);

        // Act
        var error = Record.Exception(() => arcs.IsReversed(index));

        // Assert
        var rangeError = Assert.IsType<ArgumentOutOfRangeException>(error);
        Assert.Equal("index", rangeError.ParamName);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(int.MaxValue)]
    public void IsReversed_DefaultSet_HasNoReadableOrientation(
        int index
    )
    {
        // Arrange
        var arcs = default(GraphArcSet);

        // Act
        var error = Record.Exception(() => arcs.IsReversed(index));

        // Assert
        var rangeError = Assert.IsType<ArgumentOutOfRangeException>(error);
        Assert.Equal("index", rangeError.ParamName);
    }
}
