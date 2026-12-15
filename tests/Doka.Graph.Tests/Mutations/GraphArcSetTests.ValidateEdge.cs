namespace Doka.Graph.Tests;

public sealed partial class GraphArcSetTests
{
    [Theory]
    [InlineData(null, null, "source")]
    [InlineData(null, "target", "source")]
    [InlineData("source", null, "target")]
    public void ValidateEdge_PublicNullEndpoints_PrecedeKindValidationAndComparer(
        string? source,
        string? target,
        string expectedParameter
    )
    {
        // Arrange
        var rules = new GraphRules(GraphKind.Directed);
        var comparer = new CountingComparer(failure: new InvalidOperationException("Unexpected comparison."));

        // Act
        // WHY: Intentionally violate the annotated caller contract to check endpoint precedence.
        var error = Record.Exception(() => rules.ValidateEdge(source!, target!, (EdgeKind)17, comparer));

        // Assert
        var nullError = Assert.IsType<ArgumentNullException>(error);
        Assert.Equal(expectedParameter, nullError.ParamName);
        Assert.Equal(0, comparer.EqualsCalls);
        Assert.Equal(0, comparer.HashCalls);
    }

    [Theory]
    [InlineData(-1, false)]
    [InlineData(-1, true)]
    [InlineData(2, false)]
    [InlineData(2, true)]
    public void ValidateEdge_PublicUnknownKind_DoesNotInvokeComparer(
        int rawKind,
        bool allowSelfLoops
    )
    {
        // Arrange
        var rules = new GraphRules(GraphKind.Mixed, allowSelfLoops: allowSelfLoops);
        var comparer = new CountingComparer(failure: new InvalidOperationException("Unexpected comparison."));

        // Act
        var error = Record.Exception(() => rules.ValidateEdge("same", "same", (EdgeKind)rawKind, comparer));

        // Assert
        var rangeError = Assert.IsType<ArgumentOutOfRangeException>(error);
        Assert.Equal("kind", rangeError.ParamName);
        Assert.Equal(0, comparer.EqualsCalls);
        Assert.Equal(0, comparer.HashCalls);
    }

    [Theory]
    [InlineData(GraphKind.Directed, EdgeKind.Undirected, false)]
    [InlineData(GraphKind.Directed, EdgeKind.Undirected, true)]
    [InlineData(GraphKind.Undirected, EdgeKind.Directed, false)]
    [InlineData(GraphKind.Undirected, EdgeKind.Directed, true)]
    public void ValidateEdge_PublicIncompatibleKind_DoesNotInvokeComparer(
        GraphKind graphKind,
        EdgeKind edgeKind,
        bool allowSelfLoops
    )
    {
        // Arrange
        var rules = new GraphRules(graphKind, allowSelfLoops: allowSelfLoops);
        var comparer = new CountingComparer(failure: new InvalidOperationException("Unexpected comparison."));

        // Act
        var error = Record.Exception(() => rules.ValidateEdge("same", "same", edgeKind, comparer));

        // Assert
        var graphError = Assert.IsType<GraphException>(error);
        Assert.Equal(GraphErrorCode.InvalidData, graphError.Code);
        Assert.Equal("The edge kind is not permitted by the graph definition.", graphError.Message);
        Assert.Equal(0, comparer.EqualsCalls);
        Assert.Equal(0, comparer.HashCalls);
    }

    [Theory]
    [InlineData(GraphKind.Directed, EdgeKind.Directed, "same")]
    [InlineData(GraphKind.Directed, EdgeKind.Directed, "different")]
    [InlineData(GraphKind.Undirected, EdgeKind.Undirected, "same")]
    [InlineData(GraphKind.Undirected, EdgeKind.Undirected, "different")]
    [InlineData(GraphKind.Mixed, EdgeKind.Directed, "same")]
    [InlineData(GraphKind.Mixed, EdgeKind.Directed, "different")]
    [InlineData(GraphKind.Mixed, EdgeKind.Undirected, "same")]
    [InlineData(GraphKind.Mixed, EdgeKind.Undirected, "different")]
    public void ValidateEdge_PublicAllowedSelfLoops_NeverInvokeComparer(
        GraphKind graphKind,
        EdgeKind edgeKind,
        string target
    )
    {
        // Arrange
        var rules = new GraphRules(graphKind, allowSelfLoops: true);
        var comparer = new CountingComparer(failure: new InvalidOperationException("Unexpected comparison."));

        // Act
        var error = Record.Exception(() => rules.ValidateEdge("same", target, edgeKind, comparer));

        // Assert
        Assert.Null(error);
        Assert.Equal(0, comparer.EqualsCalls);
        Assert.Equal(0, comparer.HashCalls);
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
    public void ValidateEdge_PublicForbiddenSelfLoopPolicy_InvokesQualifiedEqualityExactlyOnce(
        GraphKind graphKind,
        EdgeKind edgeKind,
        bool qualifiedIsSelf
    )
    {
        // Arrange
        var rules = new GraphRules(graphKind);
        var comparer = new CountingComparer(qualifiedIsSelf);

        // Act
        var error = Record.Exception(() => rules.ValidateEdge(
            "original-source",
            "original-target",
            edgeKind,
            comparer));

        // Assert
        if (qualifiedIsSelf)
        {
            var graphError = Assert.IsType<GraphException>(error);
            Assert.Equal(GraphErrorCode.InvalidData, graphError.Code);
            Assert.Equal("The graph definition does not permit stored self-loops.", graphError.Message);
        }
        else
        {
            Assert.Null(error);
        }

        Assert.Equal(1, comparer.EqualsCalls);
        Assert.Equal(0, comparer.HashCalls);
        Assert.Equal("original-source", comparer.LastSource);
        Assert.Equal("original-target", comparer.LastTarget);
    }

    [Theory]
    [InlineData(GraphKind.Directed, EdgeKind.Directed)]
    [InlineData(GraphKind.Undirected, EdgeKind.Undirected)]
    [InlineData(GraphKind.Mixed, EdgeKind.Directed)]
    [InlineData(GraphKind.Mixed, EdgeKind.Undirected)]
    public void ValidateEdge_PublicQualifiedComparerFailure_PreservesItsIdentity(
        GraphKind graphKind,
        EdgeKind edgeKind
    )
    {
        // Arrange
        var rules = new GraphRules(graphKind);
        var marker = new InvalidOperationException("Qualified equality failed.");
        var comparer = new CountingComparer(failure: marker);

        // Act
        var error = Record.Exception(() => rules.ValidateEdge("source", "target", edgeKind, comparer));

        // Assert
        Assert.Same(marker, error);
        Assert.Equal(1, comparer.EqualsCalls);
        Assert.Equal(0, comparer.HashCalls);
    }

    [Theory]
    [InlineData("Member", true)]
    [InlineData("MEMBER", false)]
    public void ValidateEdge_PublicNullComparer_UsesDefaultClrEquality(
        string target,
        bool expectedSelf
    )
    {
        // Arrange
        var rules = new GraphRules(GraphKind.Directed);

        // Act
        var error = Record.Exception(() => rules.ValidateEdge("Member", target, EdgeKind.Directed, comparer: null));

        // Assert
        if (expectedSelf)
        {
            var graphError = Assert.IsType<GraphException>(error);
            Assert.Equal(GraphErrorCode.InvalidData, graphError.Code);
            Assert.Equal("The graph definition does not permit stored self-loops.", graphError.Message);
        }
        else
        {
            Assert.Null(error);
        }
    }

    [Theory]
    [InlineData("MEMBER", 7, true)]
    [InlineData("Group", 7, false)]
    [InlineData("MEMBER", 8, false)]
    public void ValidateEdge_PublicQualifiedEquality_IncludesTheCompleteResourceKey(
        string targetKind,
        int targetId,
        bool expectedSelf
    )
    {
        // Arrange
        var source = new ResourceKey("Member", 7);
        var target = new ResourceKey(targetKind, targetId);
        var comparer = new ResourceComparer();
        var rules = new GraphRules(GraphKind.Directed);

        // Act
        var error = Record.Exception(() => rules.ValidateEdge(source, target, EdgeKind.Directed, comparer));

        // Assert
        if (expectedSelf)
        {
            var graphError = Assert.IsType<GraphException>(error);
            Assert.Equal(GraphErrorCode.InvalidData, graphError.Code);
            Assert.Equal("The graph definition does not permit stored self-loops.", graphError.Message);
        }
        else
        {
            Assert.Null(error);
        }

        Assert.Equal(1, comparer.EqualsCalls);
    }
}
