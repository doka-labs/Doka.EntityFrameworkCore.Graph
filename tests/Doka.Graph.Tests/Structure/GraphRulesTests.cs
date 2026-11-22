namespace Doka.Graph.Tests;

/// <summary>Checks structural rules independently from persistence and traversal implementations.</summary>
public sealed class GraphRulesTests
{
    [Theory]
    [InlineData(GraphKind.Directed)]
    [InlineData(GraphKind.Undirected)]
    [InlineData(GraphKind.Mixed)]
    public void Constructor_Rules_DefaultToSimpleGraphWithoutSelfLoops(
        GraphKind kind
    )
    {
        // Arrange
        var expectedKind = kind;

        // Act
        var rules = new GraphRules(kind);

        // Assert
        Assert.Equal(expectedKind, rules.Kind);
        Assert.False(rules.AllowSelfLoops);
        Assert.False(rules.IsMultigraph);
    }

    [Theory]
    [InlineData(GraphKind.Directed)]
    [InlineData(GraphKind.Undirected)]
    [InlineData(GraphKind.Mixed)]
    public void Constructor_Rules_PreserveExplicitIndependentOptions(
        GraphKind kind
    )
    {
        // Arrange
        var expectedKind = kind;

        // Act
        var rules = new GraphRules(kind, allowSelfLoops: true, isMultigraph: true);

        // Assert
        Assert.Equal(expectedKind, rules.Kind);
        Assert.True(rules.AllowSelfLoops);
        Assert.True(rules.IsMultigraph);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(3)]
    [InlineData(int.MaxValue)]
    public void Constructor_UnknownGraphKind_IsRejected(
        int rawKind
    )
    {
        // Arrange
        var kind = (GraphKind)rawKind;

        // Act
        var error = Record.Exception(() => new GraphRules(kind));

        // Assert
        var rangeError = Assert.IsType<ArgumentOutOfRangeException>(error);
        Assert.Equal("kind", rangeError.ParamName);
    }

    [Theory]
    [InlineData(GraphKind.Directed, EdgeKind.Directed)]
    [InlineData(GraphKind.Undirected, EdgeKind.Undirected)]
    [InlineData(GraphKind.Mixed, EdgeKind.Directed)]
    [InlineData(GraphKind.Mixed, EdgeKind.Undirected)]
    public void ValidateEdge_PermittedNonSelfEdge_IsAccepted(
        GraphKind graphKind,
        EdgeKind edgeKind
    )
    {
        // Arrange
        var rules = new GraphRules(graphKind);

        // Act
        var error = Record.Exception(() => rules.ValidateEdge(1, 2, edgeKind));

        // Assert
        Assert.Null(error);
    }

    [Theory]
    [InlineData(GraphKind.Directed, EdgeKind.Undirected)]
    [InlineData(GraphKind.Undirected, EdgeKind.Directed)]
    public void ValidateEdge_IncompatibleEdgeKind_ProducesClassifiedFailure(
        GraphKind graphKind,
        EdgeKind edgeKind
    )
    {
        // Arrange
        var rules = new GraphRules(graphKind);

        // Act
        var error = Record.Exception(() => rules.ValidateEdge(1, 2, edgeKind));

        // Assert
        var graphError = Assert.IsType<GraphException>(error);
        Assert.Equal(GraphErrorCode.InvalidData, graphError.Code);
        Assert.Equal("The edge kind is not permitted by the graph definition.", graphError.Message);
    }

    [Theory]
    [InlineData(GraphKind.Directed, EdgeKind.Directed)]
    [InlineData(GraphKind.Undirected, EdgeKind.Undirected)]
    [InlineData(GraphKind.Mixed, EdgeKind.Directed)]
    [InlineData(GraphKind.Mixed, EdgeKind.Undirected)]
    public void ValidateEdge_SelfLoop_IsRejectedByDefault(
        GraphKind graphKind,
        EdgeKind edgeKind
    )
    {
        // Arrange
        var rules = new GraphRules(graphKind);

        // Act
        var error = Record.Exception(() => rules.ValidateEdge(7, 7, edgeKind));

        // Assert
        var graphError = Assert.IsType<GraphException>(error);
        Assert.Equal(GraphErrorCode.InvalidData, graphError.Code);
        Assert.Equal("The graph definition does not permit stored self-loops.", graphError.Message);
    }

    [Theory]
    [InlineData(EdgeKind.Directed)]
    [InlineData(EdgeKind.Undirected)]
    public void ValidateEdge_ExplicitSelfLoopOption_AcceptsStoredSelfEdge(
        EdgeKind edgeKind
    )
    {
        // Arrange
        var rules = new GraphRules(GraphKind.Mixed, allowSelfLoops: true);

        // Act
        var error = Record.Exception(() => rules.ValidateEdge(7, 7, edgeKind));

        // Assert
        Assert.Null(error);
    }

    [Fact]
    public void ValidateEdge_MultigraphMode_DoesNotImplicitlyPermitSelfLoops()
    {
        // Arrange
        var rules = new GraphRules(GraphKind.Directed, isMultigraph: true);

        // Act
        var error = Record.Exception(() => rules.ValidateEdge(7, 7, EdgeKind.Directed));

        // Assert
        var graphError = Assert.IsType<GraphException>(error);
        Assert.Equal(GraphErrorCode.InvalidData, graphError.Code);
        Assert.Equal("The graph definition does not permit stored self-loops.", graphError.Message);
    }

    [Fact]
    public void ValidateEdge_SelfLoopValidation_ConsumesQualifiedCompleteKeyEquality()
    {
        // Arrange
        var rules = new GraphRules(GraphKind.Directed);
        var comparer = StringComparer.OrdinalIgnoreCase;

        // Act
        var error = Record.Exception(() => rules.ValidateEdge("Member", "MEMBER", EdgeKind.Directed, comparer));

        // Assert
        var graphError = Assert.IsType<GraphException>(error);
        Assert.Equal(GraphErrorCode.InvalidData, graphError.Code);
        Assert.Equal("The graph definition does not permit stored self-loops.", graphError.Message);
    }

    [Fact]
    public void ValidateEdge_DefaultClrEquality_DoesNotInventCaseInsensitiveIdentity()
    {
        // Arrange
        var rules = new GraphRules(GraphKind.Directed);

        // Act
        var error = Record.Exception(() => rules.ValidateEdge("Member", "MEMBER", EdgeKind.Directed));

        // Assert
        Assert.Null(error);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(2)]
    public void ValidateEdge_UnknownEdgeKind_CannotBeAdmittedByMixedGraph(
        int rawKind
    )
    {
        // Arrange
        var rules = new GraphRules(GraphKind.Mixed);

        // Act
        var error = Record.Exception(() => rules.ValidateEdge(1, 2, (EdgeKind)rawKind));

        // Assert
        var rangeError = Assert.IsType<ArgumentOutOfRangeException>(error);
        Assert.Equal("kind", rangeError.ParamName);
    }

    [Theory]
    [InlineData(null, "target", "source")]
    [InlineData("source", null, "target")]
    public void ValidateEdge_EdgeValidation_RejectsNullEndpoint(
        string? source,
        string? target,
        string parameterName
    )
    {
        // Arrange
        var rules = new GraphRules(GraphKind.Directed);

        // Act
        // WHY: Intentionally violate the annotated caller contract to check the runtime boundary.
        var error = Record.Exception(() => rules.ValidateEdge(source!, target!, EdgeKind.Directed));

        // Assert
        var nullError = Assert.IsType<ArgumentNullException>(error);
        Assert.Equal(parameterName, nullError.ParamName);
    }

    [Theory]
    [InlineData(GraphReferenceRole.Graph)]
    [InlineData(GraphReferenceRole.Node)]
    [InlineData(GraphReferenceRole.Edge)]
    public void Constructor_RequiredReferenceFailure_RetainsItsRoleAndReason(
        GraphReferenceRole role
    )
    {
        // Arrange
        const string? message = "A required operand is missing.";

        // Act
        var error = new GraphReferenceException(role, message);

        // Assert
        Assert.Equal(GraphErrorCode.RequiredReferenceMissing, error.Code);
        Assert.Equal(role, error.Role);
        Assert.Equal(message, error.Message);
    }

    [Fact]
    public void Constructor_UnknownReferenceRole_IsRejected()
    {
        // Arrange
        const GraphReferenceRole role = (GraphReferenceRole)17;

        // Act
        var error = Record.Exception(() => new GraphReferenceException(role, "Missing operand."));

        // Assert
        var rangeError = Assert.IsType<ArgumentOutOfRangeException>(error);
        Assert.Equal("role", rangeError.ParamName);
    }

    [Fact]
    public void Constructor_GraphFailure_PreservesExplicitOriginalCause()
    {
        // Arrange
        var original = new InvalidOperationException("Original failure.");

        // Act
        var error = new GraphException(GraphErrorCode.InvalidData, "Classified failure.", original);

        // Assert
        Assert.Same(original, error.InnerException);
    }

    [Fact]
    public void Constructor_UnknownGraphErrorCode_IsRejected()
    {
        // Arrange
        const GraphErrorCode code = (GraphErrorCode)71;

        // Act
        var error = Record.Exception(() => new GraphException(code, "Unknown failure."));

        // Assert
        var rangeError = Assert.IsType<ArgumentOutOfRangeException>(error);
        Assert.Equal("code", rangeError.ParamName);
    }
}
