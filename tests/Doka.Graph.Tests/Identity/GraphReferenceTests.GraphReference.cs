namespace Doka.Graph.Tests;

public sealed partial class GraphReferenceTests
{
    [Fact]
    public void GraphReference_EqualGraphKeys_HaveValueEquality()
    {
        // Arrange
        var left = new GraphReference<(int Tenant, int Source)>((3, 9));
        var right = new GraphReference<(int Tenant, int Source)>((3, 9));

        // Act
        var equal = left == right;

        // Assert
        Assert.True(equal);
        Assert.Equal(left.GetHashCode(), right.GetHashCode());
    }

    [Fact]
    public void GraphReference_CompositeGraphKey_RetainsItsSourceScope()
    {
        // Arrange
        var left = new GraphReference<(int Tenant, int Source)>((3, 9));
        var right = new GraphReference<(int Tenant, int Source)>((3, 10));

        // Act
        var different = left != right;

        // Assert
        Assert.True(different);
    }

    [Fact]
    public void GraphReference_DefaultGraphReferenceWithReferenceKey_IsRejectedAtUseBoundary()
    {
        // Arrange
        var reference = default(GraphReference<string>);

        // Act
        var error = Record.Exception(reference.EnsureValid);

        // Assert
        Assert.IsType<InvalidOperationException>(error);
    }

    [Fact]
    public void GraphReference_ZeroValuedGraphKey_IsNotArbitrarilyRejected()
    {
        // Arrange
        var reference = default(GraphReference<Guid>);

        // Act
        var error = Record.Exception(reference.EnsureValid);

        // Assert
        Assert.Null(error);
        Assert.Equal(Guid.Empty, reference.Key);
    }

    [Fact]
    public void GraphReference_SameLocalNodeKeyInDifferentGraphs_DoesNotMerge()
    {
        // Arrange
        var first = new NodeReference<int, int>(new GraphReference<int>(1), 17);
        var second = new NodeReference<int, int>(new GraphReference<int>(2), 17);

        // Act
        var equal = first == second;

        // Assert
        Assert.False(equal);
    }

    [Fact]
    public void GraphReference_CompleteNodeKey_RetainsResourceKind()
    {
        // Arrange
        var graph = new GraphReference<int>(1);
        var first = new NodeReference<int, (string Kind, int Id)>(graph, ("user", 17));
        var second = new NodeReference<int, (string Kind, int Id)>(graph, ("group", 17));

        // Act
        var different = first != second;

        // Assert
        Assert.True(different);
    }

    [Fact]
    public void GraphReference_DefaultNodeReference_RejectsMissingNodeKey()
    {
        // Arrange
        var reference = default(NodeReference<int, string>);

        // Act
        var error = Record.Exception(reference.EnsureValid);

        // Assert
        Assert.IsType<InvalidOperationException>(error);
    }

    [Fact]
    public void GraphReference_DefaultNodeReferenceWithValueTypeKeys_RemainsRepresentable()
    {
        // Arrange
        var reference = default(NodeReference<int, int>);

        // Act
        var error = Record.Exception(reference.EnsureValid);

        // Assert
        Assert.Null(error);
        Assert.Equal(0, reference.Key);
    }

    [Theory]
    [InlineData(EdgeKind.Directed, false)]
    [InlineData(EdgeKind.Undirected, true)]
    public void GraphReference_SimpleEdgeDirection_ControlsReversedEndpointIdentity(
        EdgeKind kind,
        bool expectedEqual
    )
    {
        // Arrange
        var first = new SimpleEdgeKey<int>(1, 2, kind);
        var second = new SimpleEdgeKey<int>(2, 1, kind);

        // Act
        var equal = first == second;

        // Assert
        Assert.Equal(expectedEqual, equal);
    }

    [Fact]
    public void GraphReference_DefaultSimpleKey_RejectsMissingReferenceEndpoints()
    {
        // Arrange
        var key = default(SimpleEdgeKey<string>);

        // Act
        var error = Record.Exception(key.EnsureValid);

        // Assert
        Assert.IsType<InvalidOperationException>(error);
    }

    [Fact]
    public void GraphReference_IndependentEdgeIdentity_SurvivesChangedDescription()
    {
        // Arrange
        var graph = new GraphReference<int>(3);
        var first = new EdgeReference<int, int, long>(graph, 19, 1, 2, EdgeKind.Directed);
        var replaced = new EdgeReference<int, int, long>(graph, 19, 5, 7, EdgeKind.Undirected);

        // Act
        var equal = first == replaced;

        // Assert
        Assert.True(equal);
        Assert.Equal(first.GetHashCode(), replaced.GetHashCode());
        Assert.NotEqual(first.Source, replaced.Source);
    }

    [Fact]
    public void GraphReference_ParallelEdges_RetainTheirIndependentIdentities()
    {
        // Arrange
        var graph = new GraphReference<int>(3);
        var first = new EdgeReference<int, int, long>(graph, 19, 1, 2, EdgeKind.Directed);
        var parallel = new EdgeReference<int, int, long>(graph, 20, 1, 2, EdgeKind.Directed);

        // Act
        var different = first != parallel;

        // Assert
        Assert.True(different);
    }

    [Fact]
    public void GraphReference_DefaultEdgeReference_RejectsMissingReferenceKeys()
    {
        // Arrange
        var reference = default(EdgeReference<int, string, int>);

        // Act
        var error = Record.Exception(reference.EnsureValid);

        // Assert
        Assert.IsType<InvalidOperationException>(error);
    }

    [Fact]
    public void GraphReference_Equal_CompleteDomainsAreValuesRatherThanProducerObjectIdentities()
    {
        // Arrange
        var firstDomain = Domain();
        var secondDomain = Domain();
        var first = new GraphReference<int>(firstDomain, 7);
        var second = new GraphReference<int>(secondDomain, 7);

        // Act
        var equal = first == second;

        // Assert
        Assert.NotSame(firstDomain, secondDomain);
        Assert.True(equal);
        Assert.Equal(first.GetHashCode(), second.GetHashCode());
        Assert.Equal(firstDomain, (object)secondDomain);
        Assert.False(firstDomain.Equals(null));

        // WHY: The assertion proves that a domain never equals an unrelated value.
        // ReSharper disable once SuspiciousTypeConversion.Global
        Assert.False(firstDomain.Equals("memberships"));
    }

    [Fact]
    public void GraphReference_EqualBoundDomains_RemainSymmetricAndTransitive()
    {
        // Arrange
        var first = new GraphReference<int>(Domain(), 7);
        var second = new GraphReference<int>(Domain(), 7);
        var third = new GraphReference<int>(Domain(), 7);

        // Act
        var firstToSecond = first == second;
        var secondToFirst = second == first;
        var secondToThird = second == third;
        var firstToThird = first == third;

        // Assert
        Assert.True(firstToSecond);
        Assert.True(secondToFirst);
        Assert.True(secondToThird);
        Assert.True(firstToThird);
        Assert.Equal(first.GetHashCode(), third.GetHashCode());
    }

    [Fact]
    public void GraphReference_RelativeGraphValues_AreNotWildcardsBetweenCompleteDomains()
    {
        // Arrange
        var first = new GraphReference<int>(Domain(), 7);
        var relative = new GraphReference<int>(7);
        var otherDomain = new GraphReference<int>(Domain(1), 7);

        // Act
        var firstToRelative = first == relative;
        var relativeToFirst = relative == first;
        var relativeToOther = relative == otherDomain;
        var firstToOther = first == otherDomain;

        // Assert
        Assert.False(firstToRelative);
        Assert.False(relativeToFirst);
        Assert.False(relativeToOther);
        Assert.False(firstToOther);
        Assert.Null(relative.Domain);
    }

    [Fact]
    public void GraphReference_BoundZeroValuedKeys_RemainValidWithoutInventedMissingSentinels()
    {
        // Arrange
        var graph = new GraphReference<Guid>(Domain(), Guid.Empty);
        var node = new NodeReference<Guid, int>(graph, 0);
        var edge = new EdgeReference<Guid, int, long>(graph, 0, 0, 0, EdgeKind.Directed);

        // Act
        var graphError = Record.Exception(graph.EnsureValid);
        var nodeError = Record.Exception(node.EnsureValid);
        var edgeError = Record.Exception(edge.EnsureValid);

        // Assert
        Assert.Null(graphError);
        Assert.Null(nodeError);
        Assert.Null(edgeError);
        Assert.Same(graph.Domain, edge.Graph.Domain);
    }

    [Fact]
    public void GraphReference_BoundIndependentEdgeIdentity_SurvivesAChangedObservedDescription()
    {
        // Arrange
        var first = new EdgeReference<int, int, long>(
            new GraphReference<int>(Domain(), 7),
            19,
            1,
            2,
            EdgeKind.Directed);

        var second = new EdgeReference<int, int, long>(
            new GraphReference<int>(Domain(), 7),
            19,
            4,
            5,
            EdgeKind.Undirected);

        // Act
        var equal = first == second;

        // Assert
        Assert.True(equal);
        Assert.Equal(first.GetHashCode(), second.GetHashCode());
    }
}
