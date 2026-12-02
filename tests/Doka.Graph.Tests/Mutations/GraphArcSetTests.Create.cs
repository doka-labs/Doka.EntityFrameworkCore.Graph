namespace Doka.Graph.Tests;

public sealed partial class GraphArcSetTests
{
    [Theory]
    [InlineData(GraphKind.Directed, EdgeKind.Directed, false, false, 1)]
    [InlineData(GraphKind.Directed, EdgeKind.Directed, false, true, 1)]
    [InlineData(GraphKind.Directed, EdgeKind.Directed, true, false, 1)]
    [InlineData(GraphKind.Directed, EdgeKind.Directed, true, true, 1)]
    [InlineData(GraphKind.Undirected, EdgeKind.Undirected, false, false, 2)]
    [InlineData(GraphKind.Undirected, EdgeKind.Undirected, false, true, 2)]
    [InlineData(GraphKind.Undirected, EdgeKind.Undirected, true, false, 1)]
    [InlineData(GraphKind.Undirected, EdgeKind.Undirected, true, true, 1)]
    [InlineData(GraphKind.Mixed, EdgeKind.Directed, false, false, 1)]
    [InlineData(GraphKind.Mixed, EdgeKind.Directed, false, true, 1)]
    [InlineData(GraphKind.Mixed, EdgeKind.Directed, true, false, 1)]
    [InlineData(GraphKind.Mixed, EdgeKind.Directed, true, true, 1)]
    [InlineData(GraphKind.Mixed, EdgeKind.Undirected, false, false, 2)]
    [InlineData(GraphKind.Mixed, EdgeKind.Undirected, false, true, 2)]
    [InlineData(GraphKind.Mixed, EdgeKind.Undirected, true, false, 1)]
    [InlineData(GraphKind.Mixed, EdgeKind.Undirected, true, true, 1)]
    public void Create_CompleteOrientations_PreserveTheOriginalBeforeAnyReverse(
        GraphKind graphKind,
        EdgeKind edgeKind,
        bool isSelf,
        bool isMultigraph,
        int expectedCount
    )
    {
        // Arrange
        var rules = new GraphRules(graphKind, allowSelfLoops: isSelf, isMultigraph: isMultigraph);

        // Act
        var arcs = GraphArcSet.Create(rules, edgeKind, isSelf);
        var originalIsReversed = arcs.IsReversed(0);
        var secondIsReversed = arcs.Count > 1
            ? arcs.IsReversed(1)
            : (bool?)null;

        // Assert
        Assert.Equal(expectedCount, arcs.Count);
        Assert.False(originalIsReversed);
        Assert.Equal(
            expectedCount is 2
                ? true
                : null,
            secondIsReversed);
    }

    [Theory]
    [InlineData(GraphKind.Directed, EdgeKind.Directed, false)]
    [InlineData(GraphKind.Directed, EdgeKind.Directed, true)]
    [InlineData(GraphKind.Undirected, EdgeKind.Undirected, false)]
    [InlineData(GraphKind.Undirected, EdgeKind.Undirected, true)]
    [InlineData(GraphKind.Mixed, EdgeKind.Directed, false)]
    [InlineData(GraphKind.Mixed, EdgeKind.Directed, true)]
    [InlineData(GraphKind.Mixed, EdgeKind.Undirected, false)]
    [InlineData(GraphKind.Mixed, EdgeKind.Undirected, true)]
    public void Create_ForbiddenSelfLoop_CannotProduceAnArcSet(
        GraphKind graphKind,
        EdgeKind edgeKind,
        bool isMultigraph
    )
    {
        // Arrange
        var rules = new GraphRules(graphKind, isMultigraph: isMultigraph);

        // Act
        var error = Record.Exception(() => GraphArcSet.Create(rules, edgeKind, isSelf: true));

        // Assert
        var graphError = Assert.IsType<GraphException>(error);
        Assert.Equal(GraphErrorCode.InvalidData, graphError.Code);
        Assert.Equal("The graph definition does not permit stored self-loops.", graphError.Message);
    }

    [Theory]
    [InlineData(GraphKind.Directed, EdgeKind.Undirected, false)]
    [InlineData(GraphKind.Directed, EdgeKind.Undirected, true)]
    [InlineData(GraphKind.Undirected, EdgeKind.Directed, false)]
    [InlineData(GraphKind.Undirected, EdgeKind.Directed, true)]
    public void Create_IncompatibleKind_PrecedesQualifiedSelfRejection(
        GraphKind graphKind,
        EdgeKind edgeKind,
        bool isSelf
    )
    {
        // Arrange
        var rules = new GraphRules(graphKind);

        // Act
        var error = Record.Exception(() => GraphArcSet.Create(rules, edgeKind, isSelf));

        // Assert
        var graphError = Assert.IsType<GraphException>(error);
        Assert.Equal(GraphErrorCode.InvalidData, graphError.Code);
        Assert.Equal("The edge kind is not permitted by the graph definition.", graphError.Message);
    }

    [Theory]
    [InlineData(-1, false)]
    [InlineData(-1, true)]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(int.MaxValue, false)]
    [InlineData(int.MaxValue, true)]
    public void Create_UnknownKind_PrecedesQualifiedSelfRejection(
        int rawKind,
        bool isSelf
    )
    {
        // Arrange
        var rules = new GraphRules(GraphKind.Mixed);

        // Act
        var error = Record.Exception(() => GraphArcSet.Create(rules, (EdgeKind)rawKind, isSelf));

        // Assert
        var rangeError = Assert.IsType<ArgumentOutOfRangeException>(error);
        Assert.Equal("kind", rangeError.ParamName);
    }

    [Fact]
    public void Create_MissingRules_PrecedesInvalidKind()
    {
        // Arrange
        const EdgeKind invalidKind = (EdgeKind)17;

        // Act
        // WHY: Intentionally violate the annotated caller contract to check the runtime boundary.
        var error = Record.Exception(() => GraphArcSet.Create(null!, invalidKind, isSelf: true));

        // Assert
        var nullError = Assert.IsType<ArgumentNullException>(error);
        Assert.Equal("rules", nullError.ParamName);
    }

    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 1)]
    public void Create_AdapterQualifiedEquality_DeterminesUndirectedExpansion(
        bool ignoreCase,
        int expectedCount
    )
    {
        // Arrange
        var comparer = ignoreCase
            ? StringComparer.OrdinalIgnoreCase
            : StringComparer.Ordinal;

        var isSelf = comparer.Equals("Member", "MEMBER");
        var rules = new GraphRules(GraphKind.Undirected, allowSelfLoops: true);

        // Act
        var arcs = GraphArcSet.Create(rules, EdgeKind.Undirected, isSelf);

        // Assert
        Assert.Equal(expectedCount, arcs.Count);
        Assert.False(arcs.IsReversed(0));
    }
}
