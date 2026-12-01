namespace Doka.Graph.Tests;

public sealed partial class GraphReferenceTests
{
    [Fact]
    public void Equals_DefaultGraphEquality_DoesNotAdoptAnUnconfiguredCollation()
    {
        // Arrange
        var left = new GraphReference<string>("source");
        var right = new GraphReference<string>("SOURCE");

        // Act
        var equal = left.Equals(right);

        // Assert
        Assert.False(equal);
    }

    [Fact]
    public void Equals_QualifiedNodeComparer_DoesNotDiscardGraphScope()
    {
        // Arrange
        var comparer = NodeReference.CreateComparer<string, string>(
            StringComparer.OrdinalIgnoreCase,
            StringComparer.OrdinalIgnoreCase);

        var first = new NodeReference<string, string>(new GraphReference<string>("source-a"), "member");
        var second = new NodeReference<string, string>(new GraphReference<string>("source-b"), "MEMBER");

        // Act
        var equal = comparer.Equals(first, second);

        // Assert
        Assert.False(equal);
    }

    [Fact]
    public void Equals_SimpleEdgeIdentity_DoesNotApplyComponentwiseMinMax()
    {
        // Arrange
        var actualPair = new SimpleEdgeKey<(int, int)>((1, 9), (2, 3), EdgeKind.Undirected);
        var fabricatedPair = new SimpleEdgeKey<(int, int)>((1, 3), (2, 9), EdgeKind.Undirected);

        // Act
        var equal = actualPair.Equals(fabricatedPair);

        // Assert
        Assert.False(equal);
    }

    [Fact]
    public void Equals_DirectedAndUndirectedRelationships_HaveIndependentIdentity()
    {
        // Arrange
        var directed = new SimpleEdgeKey<int>(1, 2, EdgeKind.Directed);
        var undirected = new SimpleEdgeKey<int>(1, 2, EdgeKind.Undirected);

        // Act
        var equal = directed.Equals(undirected);

        // Assert
        Assert.False(equal);
    }

    [Fact]
    public void Equals_SameEdgeKeyInDifferentGraphs_DoesNotMerge()
    {
        // Arrange
        var first = new EdgeReference<int, int, long>(new GraphReference<int>(3), 19, 1, 2, EdgeKind.Directed);
        var second = new EdgeReference<int, int, long>(new GraphReference<int>(4), 19, 1, 2, EdgeKind.Directed);

        // Act
        var equal = first.Equals(second);

        // Assert
        Assert.False(equal);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    [InlineData(9)]
    [InlineData(10)]
    [InlineData(11)]
    [InlineData(12)]
    [InlineData(13)]
    public void Equals_Every_CompleteDomainCoordinateKeepsGraphNodeAndEdgeAddressesDistinct(
        int differentCoordinate
    )
    {
        // Arrange
        var first = new GraphReference<int>(Domain(), 7);
        var second = new GraphReference<int>(Domain(differentCoordinate), 7);
        var firstNode = new NodeReference<int, int>(first, 42);
        var secondNode = new NodeReference<int, int>(second, 42);
        var firstEdge = new EdgeReference<int, int, long>(first, 19, 1, 2, EdgeKind.Directed);
        var secondEdge = new EdgeReference<int, int, long>(second, 19, 1, 2, EdgeKind.Directed);

        // Act
        var graphEqual = first.Equals(second);
        var nodeEqual = firstNode.Equals(secondNode);
        var edgeEqual = firstEdge.Equals(secondEdge);

        // Assert
        Assert.False(graphEqual);
        Assert.False(nodeEqual);
        Assert.False(edgeEqual);
    }

    [Fact]
    public void Equals_RelativeNodeAndEdgeValues_NeverEqualACompleteBoundAddress()
    {
        // Arrange
        var bound = new GraphReference<int>(Domain(), 7);
        var relative = new GraphReference<int>(7);
        var boundNode = new NodeReference<int, int>(bound, 42);
        var relativeNode = new NodeReference<int, int>(relative, 42);
        var boundEdge = new EdgeReference<int, int, long>(bound, 19, 1, 2, EdgeKind.Directed);
        var relativeEdge = new EdgeReference<int, int, long>(relative, 19, 1, 2, EdgeKind.Directed);

        // Act
        var boundNodeEqual = boundNode.Equals(relativeNode);
        var relativeNodeEqual = relativeNode.Equals(boundNode);
        var boundEdgeEqual = boundEdge.Equals(relativeEdge);
        var relativeEdgeEqual = relativeEdge.Equals(boundEdge);

        // Assert
        Assert.False(boundNodeEqual);
        Assert.False(relativeNodeEqual);
        Assert.False(boundEdgeEqual);
        Assert.False(relativeEdgeEqual);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(7)]
    [InlineData(8)]
    [InlineData(9)]
    [InlineData(10)]
    [InlineData(11)]
    [InlineData(12)]
    [InlineData(13)]
    public void Equals_QualifiedComparers_NeverEraseRelativeOrForeignAddressDomains(
        int otherDomain
    )
    {
        // Arrange
        var firstGraph = new GraphReference<string>(Domain(), "scope");
        var secondGraph = otherDomain is 0
            ? new GraphReference<string>("SCOPE")
            : new GraphReference<string>(Domain(otherDomain), "SCOPE");

        var graphComparer = GraphReference.CreateComparer<string>(StringComparer.OrdinalIgnoreCase);
        var nodeComparer = NodeReference.CreateComparer<string, string>(
            StringComparer.OrdinalIgnoreCase,
            StringComparer.OrdinalIgnoreCase);

        var edgeComparer = EdgeReference.CreateComparer<string, int, string>(
            StringComparer.OrdinalIgnoreCase,
            StringComparer.OrdinalIgnoreCase);

        var firstNode = new NodeReference<string, string>(firstGraph, "member");
        var secondNode = new NodeReference<string, string>(secondGraph, "MEMBER");
        var firstEdge = new EdgeReference<string, int, string>(firstGraph, "edge", 1, 2, EdgeKind.Directed);
        var secondEdge = new EdgeReference<string, int, string>(secondGraph, "EDGE", 4, 5, EdgeKind.Undirected);

        // Act
        var graphEqual = graphComparer.Equals(firstGraph, secondGraph);
        var nodeEqual = nodeComparer.Equals(firstNode, secondNode);
        var edgeEqual = edgeComparer.Equals(firstEdge, secondEdge);

        // Assert
        Assert.False(graphEqual);
        Assert.False(nodeEqual);
        Assert.False(edgeEqual);
    }

    [Fact]
    public void Equals_ForeignDomainEquality_RejectsBeforeAnyCallerKeyComparerRuns()
    {
        // Arrange
        var keys = new ThrowingStringComparer();
        var firstGraph = new GraphReference<string>(Domain(), "scope");
        var secondGraph = new GraphReference<string>(Domain(1), "scope");
        var graphs = GraphReference.CreateComparer(keys);
        var nodes = NodeReference.CreateComparer(keys, keys);
        var edges = EdgeReference.CreateComparer<string, string, string>(keys, keys);
        var firstNode = new NodeReference<string, string>(firstGraph, "node");
        var secondNode = new NodeReference<string, string>(secondGraph, "node");
        var firstEdge = new EdgeReference<string, string, string>(firstGraph, "edge", "a", "b", EdgeKind.Directed);
        var secondEdge = new EdgeReference<string, string, string>(secondGraph, "edge", "a", "b", EdgeKind.Directed);

        // Act
        var graphEqual = graphs.Equals(firstGraph, secondGraph);
        var nodeEqual = nodes.Equals(firstNode, secondNode);
        var edgeEqual = edges.Equals(firstEdge, secondEdge);

        // Assert
        Assert.False(graphEqual);
        Assert.False(nodeEqual);
        Assert.False(edgeEqual);
        Assert.Equal(0, keys.EqualsCalls);
        Assert.Equal(0, keys.HashCalls);
    }

    [Fact]
    public void Equals_StructuralAddressFields_DoNotCollapseDelimiterShapedValues()
    {
        // Arrange
        var firstDomain = new GraphReferenceDomain(
            "memberships",
            new GraphStoreAddress(1, "provider", "tcp", "alpha|beta", 3306, "gamma"));

        var secondDomain = new GraphReferenceDomain(
            "memberships",
            new GraphStoreAddress(1, "provider", "tcp", "alpha", 3306, "beta|gamma"));

        var first = new GraphReference<int>(firstDomain, 7);
        var second = new GraphReference<int>(secondDomain, 7);

        // Act
        var equal = first.Equals(second);

        // Assert
        Assert.False(equal);
    }
}
