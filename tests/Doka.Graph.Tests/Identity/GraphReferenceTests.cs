namespace Doka.Graph.Tests;

/// <summary>Checks complete typed reference identity, qualified equality, and default-state boundaries.</summary>
public sealed class GraphReferenceTests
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
    public void Add_QualifiedGraphComparer_UsesMappedEqualityAndCompatibleHashing()
    {
        // Arrange
        var comparer = GraphReference.CreateComparer<string>(StringComparer.OrdinalIgnoreCase);
        var references = new HashSet<GraphReference<string>>(comparer)
        {
            new("source"),
        };

        // Act
        var inserted = references.Add(new GraphReference<string>("SOURCE"));

        // Assert
        Assert.False(inserted);
        Assert.Single(references);
    }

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
    public void Constructor_GraphReferenceConstructor_RejectsNullKey()
    {
        // Arrange
        string? key = null;

        // Act
        // WHY: Intentionally violate the annotated caller contract to check the runtime boundary.
        var error = Record.Exception(() => new GraphReference<string>(key!));

        // Assert
        var nullError = Assert.IsType<ArgumentNullException>(error);
        Assert.Equal("key", nullError.ParamName);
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
    public void Constructor_NodeAddress_RetainsBothGraphAndCompleteNodeKey()
    {
        // Arrange
        var graph = new GraphReference<int>(13);
        var key = (Kind: "group", LocalId: 42);

        // Act
        var reference = new NodeReference<int, (string Kind, int LocalId)>(graph, key);

        // Assert
        Assert.Equal(graph, reference.Graph);
        Assert.Equal(key, reference.Key);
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
    public void Constructor_NodeConstructor_RejectsUninitializedReferenceTypeGraphKey()
    {
        // Arrange
        var graph = default(GraphReference<string>);

        // Act
        var error = Record.Exception(() => new NodeReference<string, int>(graph, 17));

        // Assert
        Assert.IsType<InvalidOperationException>(error);
    }

    [Fact]
    public void Constructor_NodeReferenceConstructor_RejectsNullKey()
    {
        // Arrange
        var graph = new GraphReference<int>(3);
        string? key = null;

        // Act
        // WHY: Intentionally violate the annotated caller contract to check the runtime boundary.
        var error = Record.Exception(() => new NodeReference<int, string>(graph, key!));

        // Assert
        var nullError = Assert.IsType<ArgumentNullException>(error);
        Assert.Equal("key", nullError.ParamName);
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

    [Fact]
    public void Add_QualifiedNodeComparer_ComposesBothKeyDomains()
    {
        // Arrange
        var comparer = NodeReference.CreateComparer<string, string>(
            StringComparer.OrdinalIgnoreCase,
            StringComparer.OrdinalIgnoreCase);

        var first = new NodeReference<string, string>(new GraphReference<string>("scope"), "member");
        var second = new NodeReference<string, string>(new GraphReference<string>("SCOPE"), "MEMBER");
        var references = new HashSet<NodeReference<string, string>>(comparer) { first };

        // Act
        var inserted = references.Add(second);

        // Assert
        Assert.False(inserted);
        Assert.Single(references);
        Assert.Equal(comparer.GetHashCode(first), comparer.GetHashCode(second));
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
    public void GetHashCode_ReversedUndirectedEdges_HaveCompatibleHashCodes()
    {
        // Arrange
        var first = new SimpleEdgeKey<(int, int)>((1, 9), (2, 3), EdgeKind.Undirected);
        var second = new SimpleEdgeKey<(int, int)>((2, 3), (1, 9), EdgeKind.Undirected);

        // Act
        var firstHash = first.GetHashCode();
        var secondHash = second.GetHashCode();

        // Assert
        Assert.Equal(firstHash, secondHash);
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
    public void Constructor_SimpleKey_PreservesSuppliedEndpointRepresentation()
    {
        // Arrange
        var first = (7, 3);
        var second = (1, 9);

        // Act
        var key = new SimpleEdgeKey<(int, int)>(first, second, EdgeKind.Undirected);

        // Assert
        Assert.Equal(first, key.First);
        Assert.Equal(second, key.Second);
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
    public void Add_QualifiedUndirectedIdentity_WorksWithCaseInsensitiveKeys()
    {
        // Arrange
        var comparer = SimpleEdgeKey.CreateComparer<string>(StringComparer.OrdinalIgnoreCase);
        var first = new SimpleEdgeKey<string>("a", "b", EdgeKind.Undirected);
        var reverse = new SimpleEdgeKey<string>("B", "A", EdgeKind.Undirected);
        var edges = new HashSet<SimpleEdgeKey<string>>(comparer) { first };

        // Act
        var inserted = edges.Add(reverse);

        // Assert
        Assert.False(inserted);
        Assert.Single(edges);
        Assert.Equal(comparer.GetHashCode(first), comparer.GetHashCode(reverse));
    }

    [Fact]
    public void Add_QualifiedDirectedIdentity_KeepsOppositeEdges()
    {
        // Arrange
        var comparer = SimpleEdgeKey.CreateComparer<string>(StringComparer.OrdinalIgnoreCase);
        var first = new SimpleEdgeKey<string>("a", "b", EdgeKind.Directed);
        var reverse = new SimpleEdgeKey<string>("B", "A", EdgeKind.Directed);
        var edges = new HashSet<SimpleEdgeKey<string>>(comparer) { first };

        // Act
        var inserted = edges.Add(reverse);

        // Assert
        Assert.True(inserted);
        Assert.Equal(2, edges.Count);
    }

    [Fact]
    public void Add_HashCollision_DoesNotMergeDifferentCompleteEndpointPairs()
    {
        // Arrange
        var comparer = SimpleEdgeKey.CreateComparer(new ConstantHashComparer());
        var edges = new HashSet<SimpleEdgeKey<int>>(comparer)
        {
            new(1, 2, EdgeKind.Undirected),
        };

        // Act
        var inserted = edges.Add(new SimpleEdgeKey<int>(1, 3, EdgeKind.Undirected));

        // Assert
        Assert.True(inserted);
        Assert.Equal(2, edges.Count);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(2)]
    public void Constructor_SimpleKey_RejectsUnknownKind(
        int rawKind
    )
    {
        // Arrange
        var kind = (EdgeKind)rawKind;

        // Act
        var error = Record.Exception(() => new SimpleEdgeKey<int>(1, 2, kind));

        // Assert
        var rangeError = Assert.IsType<ArgumentOutOfRangeException>(error);
        Assert.Equal("kind", rangeError.ParamName);
    }

    [Theory]
    [InlineData(null, "target", "first")]
    [InlineData("source", null, "second")]
    public void Constructor_SimpleKeyConstructor_RejectsNullEndpoint(
        string? first,
        string? second,
        string parameterName
    )
    {
        // Arrange
        const EdgeKind kind = EdgeKind.Directed;

        // Act
        // WHY: Intentionally violate the annotated caller contract to check the runtime boundary.
        var error = Record.Exception(() => new SimpleEdgeKey<string>(first!, second!, kind));

        // Assert
        var nullError = Assert.IsType<ArgumentNullException>(error);
        Assert.Equal(parameterName, nullError.ParamName);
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

    [Fact]
    public void Add_QualifiedEdgeIdentity_ConsumesBothMappedKeyDomains()
    {
        // Arrange
        var comparer = EdgeReference.CreateComparer<string, int, string>(
            StringComparer.OrdinalIgnoreCase,
            StringComparer.OrdinalIgnoreCase);

        var first = new EdgeReference<string, int, string>(
            new GraphReference<string>("scope"),
            "edge",
            1,
            2,
            EdgeKind.Directed);

        var second = new EdgeReference<string, int, string>(
            new GraphReference<string>("SCOPE"),
            "EDGE",
            4,
            5,
            EdgeKind.Undirected);

        var edges = new HashSet<EdgeReference<string, int, string>>(comparer) { first };

        // Act
        var inserted = edges.Add(second);

        // Assert
        Assert.False(inserted);
        Assert.Single(edges);
        Assert.Equal(comparer.GetHashCode(first), comparer.GetHashCode(second));
    }

    [Fact]
    public void Add_QualifiedEdgeIdentity_RetainsDistinctGraphScopes()
    {
        // Arrange
        var comparer = EdgeReference.CreateComparer<string, int, string>(
            StringComparer.OrdinalIgnoreCase,
            StringComparer.OrdinalIgnoreCase);

        var first = new EdgeReference<string, int, string>(
            new GraphReference<string>("source-a"),
            "edge",
            1,
            2,
            EdgeKind.Directed);

        var second = new EdgeReference<string, int, string>(
            new GraphReference<string>("source-b"),
            "EDGE",
            1,
            2,
            EdgeKind.Directed);

        var edges = new HashSet<EdgeReference<string, int, string>>(comparer) { first };

        // Act
        var inserted = edges.Add(second);

        // Assert
        Assert.True(inserted);
        Assert.Equal(2, edges.Count);
    }

    [Theory]
    [InlineData(EdgeKind.Undirected, false, 1)]
    [InlineData(EdgeKind.Directed, true, 2)]
    public void Add_QualifiedEdgeIdentity_ComposesStructuralSimpleKeyEquality(
        EdgeKind kind,
        bool expectedInserted,
        int expectedCount
    )
    {
        // Arrange
        var edgeKeyComparer = SimpleEdgeKey.CreateComparer<string>(StringComparer.OrdinalIgnoreCase);
        var comparer = EdgeReference.CreateComparer<string, string, SimpleEdgeKey<string>>(
            StringComparer.OrdinalIgnoreCase,
            edgeKeyComparer);

        var firstKey = new SimpleEdgeKey<string>("a", "b", kind);
        var reverseKey = new SimpleEdgeKey<string>("B", "A", kind);
        var first = new EdgeReference<string, string, SimpleEdgeKey<string>>(
            new GraphReference<string>("scope"),
            firstKey,
            "a",
            "b",
            kind);

        var reverse = new EdgeReference<string, string, SimpleEdgeKey<string>>(
            new GraphReference<string>("SCOPE"),
            reverseKey,
            "B",
            "A",
            kind);

        var edges = new HashSet<EdgeReference<string, string, SimpleEdgeKey<string>>>(comparer) { first };

        // Act
        var inserted = edges.Add(reverse);

        // Assert
        Assert.Equal(expectedInserted, inserted);
        Assert.Equal(expectedCount, edges.Count);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(2)]
    public void Constructor_EdgeReference_RejectsUnknownKind(
        int rawKind
    )
    {
        // Arrange
        var graph = new GraphReference<int>(3);

        // Act
        var error = Record.Exception(() => new EdgeReference<int, int, long>(graph, 19, 1, 2, (EdgeKind)rawKind));

        // Assert
        var rangeError = Assert.IsType<ArgumentOutOfRangeException>(error);
        Assert.Equal("kind", rangeError.ParamName);
    }

    [Theory]
    [InlineData(null, "source", "target", "key")]
    [InlineData("edge", null, "target", "source")]
    [InlineData("edge", "source", null, "target")]
    public void Constructor_EdgeReferenceConstructor_RejectsNullKeyOrEndpoint(
        string? key,
        string? source,
        string? target,
        string parameterName
    )
    {
        // Arrange
        var graph = new GraphReference<int>(3);

        // Act
        // WHY: Intentionally violate the annotated caller contract to check the runtime boundary.
        var error = Record.Exception(() => new EdgeReference<int, string, string>(
            graph,
            key!,
            source!,
            target!,
            EdgeKind.Directed));

        // Assert
        var nullError = Assert.IsType<ArgumentNullException>(error);
        Assert.Equal(parameterName, nullError.ParamName);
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
    public void Constructor_EdgeReference_PreservesCompleteObservedDescription()
    {
        // Arrange
        var graph = new GraphReference<int>(3);

        // Act
        var reference = new EdgeReference<int, int, long>(graph, 19, 5, 7, EdgeKind.Undirected);

        // Assert
        Assert.Equal(graph, reference.Graph);
        Assert.Equal(19, reference.Key);
        Assert.Equal(5, reference.Source);
        Assert.Equal(7, reference.Target);
        Assert.Equal(EdgeKind.Undirected, reference.Kind);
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

    [Fact]
    public void Constructor_ManualNodeAndEdgeAddresses_ShareTheirSuppliedCompleteGraphDomain()
    {
        // Arrange
        var domain = Domain();
        var graph = new GraphReference<int>(domain, 7);

        // Act
        var node = new NodeReference<int, int>(graph, 42);
        var edge = new EdgeReference<int, int, long>(graph, 19, 1, 2, EdgeKind.Directed);

        // Assert
        Assert.Same(domain, graph.Domain);
        Assert.Same(domain, node.Graph.Domain);
        Assert.Same(domain, edge.Graph.Domain);
        Assert.Equal(graph, node.Graph);
        Assert.Equal(graph, edge.Graph);
    }

    [Fact]
    public void Constructor_ExplicitKey_ReuseCreatesARelativeLocalValueWithoutForeignDomain()
    {
        // Arrange
        var foreign = new GraphReference<(int Tenant, int Source)>(Domain(), (3, 9));

        // Act
        var local = new GraphReference<(int Tenant, int Source)>(foreign.Key);

        // Assert
        Assert.Equal((3, 9), local.Key);
        Assert.Null(local.Domain);
        Assert.NotEqual(foreign, local);
    }

    [Fact]
    public void Add_CompleteDomain_DoesNotReplaceCompositeGraphScopeOrResourceKind()
    {
        // Arrange
        var domain = Domain();
        var firstGraph = new GraphReference<(int Tenant, int Source)>(domain, (3, 9));
        var otherGraph = new GraphReference<(int Tenant, int Source)>(domain, (3, 10));
        var user = new NodeReference<(int, int), (byte Kind, Guid Id)>(firstGraph, (0, Guid.Empty));
        var group = new NodeReference<(int, int), (byte Kind, Guid Id)>(firstGraph, (1, Guid.Empty));
        var otherScopeUser = new NodeReference<(int, int), (byte Kind, Guid Id)>(otherGraph, (0, Guid.Empty));
        var references = new HashSet<NodeReference<(int, int), (byte, Guid)>> { user };

        // Act
        var addedGroup = references.Add(group);
        var addedOtherScope = references.Add(otherScopeUser);

        // Assert
        Assert.True(addedGroup);
        Assert.True(addedOtherScope);
        Assert.Equal(3, references.Count);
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
    public void Add_QualifiedGraphEquality_UsesExactDomainAndMappedGraphKeysTogether()
    {
        // Arrange
        var comparer = GraphReference.CreateComparer<string>(StringComparer.OrdinalIgnoreCase);
        var first = new GraphReference<string>(Domain(), "scope");
        var second = new GraphReference<string>(Domain(), "SCOPE");
        var references = new HashSet<GraphReference<string>>(comparer) { first };

        // Act
        var inserted = references.Add(second);

        // Assert
        Assert.False(inserted);
        Assert.Single(references);
        Assert.Equal(comparer.GetHashCode(first), comparer.GetHashCode(second));
        Assert.NotEqual(first, second);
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
    public void Add_QualifiedNodeEqualityHashes_CompleteDomainsWithoutCopyingThem()
    {
        // Arrange
        var comparer = NodeReference.CreateComparer<string, string>(
            StringComparer.OrdinalIgnoreCase,
            StringComparer.OrdinalIgnoreCase);

        var first = new NodeReference<string, string>(new GraphReference<string>(Domain(), "scope"), "member");
        var second = new NodeReference<string, string>(new GraphReference<string>(Domain(), "SCOPE"), "MEMBER");
        var references = new HashSet<NodeReference<string, string>>(comparer) { first };

        // Act
        var inserted = references.Add(second);

        // Assert
        Assert.False(inserted);
        Assert.Single(references);
        Assert.Equal(comparer.GetHashCode(first), comparer.GetHashCode(second));
    }

    [Fact]
    public void Add_QualifiedIndependentEdgeIdentity_KeepsDomainAndIgnoresObservedDescription()
    {
        // Arrange
        var comparer = EdgeReference.CreateComparer<string, int, string>(
            StringComparer.OrdinalIgnoreCase,
            StringComparer.OrdinalIgnoreCase);

        var first = new EdgeReference<string, int, string>(
            new GraphReference<string>(Domain(), "scope"),
            "edge",
            1,
            2,
            EdgeKind.Directed);

        var second = new EdgeReference<string, int, string>(
            new GraphReference<string>(Domain(), "SCOPE"),
            "EDGE",
            4,
            5,
            EdgeKind.Undirected);

        var references = new HashSet<EdgeReference<string, int, string>>(comparer) { first };

        // Act
        var inserted = references.Add(second);

        // Assert
        Assert.False(inserted);
        Assert.Single(references);
        Assert.Equal(comparer.GetHashCode(first), comparer.GetHashCode(second));
        Assert.NotEqual(first.Source, second.Source);
    }

    [Theory]
    [InlineData(EdgeKind.Undirected, false, false, 1)]
    [InlineData(EdgeKind.Undirected, true, true, 2)]
    [InlineData(EdgeKind.Directed, false, true, 2)]
    [InlineData(EdgeKind.Directed, true, true, 2)]
    public void Add_QualifiedBoundEdges_PreserveSimpleDirectionAndCompleteDomain(
        EdgeKind kind,
        bool differentDomain,
        bool expectedInserted,
        int expectedCount
    )
    {
        // Arrange
        var keyComparer = SimpleEdgeKey.CreateComparer<string>(StringComparer.OrdinalIgnoreCase);
        var comparer = EdgeReference.CreateComparer<string, string, SimpleEdgeKey<string>>(
            StringComparer.OrdinalIgnoreCase,
            keyComparer);

        var firstGraph = new GraphReference<string>(Domain(), "scope");
        var secondGraph = new GraphReference<string>(
            Domain(
                differentDomain
                    ? 1
                    : 0),
            "SCOPE");

        var firstKey = new SimpleEdgeKey<string>("a", "b", kind);
        var reverseKey = new SimpleEdgeKey<string>("B", "A", kind);
        var first = new EdgeReference<string, string, SimpleEdgeKey<string>>(firstGraph, firstKey, "a", "b", kind);
        var reverse = new EdgeReference<string, string, SimpleEdgeKey<string>>(secondGraph, reverseKey, "B", "A", kind);
        var references = new HashSet<EdgeReference<string, string, SimpleEdgeKey<string>>>(comparer) { first };

        // Act
        var inserted = references.Add(reverse);

        // Assert
        Assert.Equal(expectedInserted, inserted);
        Assert.Equal(expectedCount, references.Count);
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
    public void Add_QualifiedGraphHashCollision_StillComparesTheCompleteInstanceKey()
    {
        // Arrange
        var comparer = GraphReference.CreateComparer(new ConstantHashComparer());
        var first = new GraphReference<int>(Domain(), 7);
        var second = new GraphReference<int>(Domain(), 8);
        var references = new HashSet<GraphReference<int>>(comparer) { first };

        // Act
        var inserted = references.Add(second);

        // Assert
        Assert.True(inserted);
        Assert.Equal(comparer.GetHashCode(first), comparer.GetHashCode(second));
        Assert.Equal(2, references.Count);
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

    [Fact]
    public void Constructor_NonTcpAddressData_DoesNotInventADatabaseOrPortRequirementInCore()
    {
        // Arrange
        var address = new GraphStoreAddress(1, "file-provider", "file", "graph.db", null, string.Empty);

        // Act
        var domain = new GraphReferenceDomain("memberships", address);

        // Assert
        Assert.Equal(address, domain.StoreAddress);
        Assert.Equal("memberships", domain.DefinitionIdentity);
        Assert.Null(domain.StoreAddress.Port);
        Assert.Equal(string.Empty, domain.StoreAddress.Database);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    public void Constructor_StoreAddress_RejectsAnUninitializedFormat(
        int format
    )
    {
        // Arrange
        const string? provider = "provider";

        // Act
        var error = Record.Exception(() => new GraphStoreAddress(format, provider, "tcp", "db", 3306, "graph"));

        // Assert
        var rangeError = Assert.IsType<ArgumentOutOfRangeException>(error);
        Assert.Equal("format", rangeError.ParamName);
    }

    [Theory]
    [InlineData(0, "provider")]
    [InlineData(1, "transport")]
    [InlineData(2, "endpoint")]
    [InlineData(3, "database")]
    public void Constructor_StoreAddress_RejectsNullRequiredCoordinates(
        int coordinate,
        string expectedParameter
    )
    {
        // Arrange
        var provider = coordinate is 0
            ? null
            : "provider";

        var transport = coordinate is 1
            ? null
            : "tcp";

        var endpoint = coordinate is 2
            ? null
            : "db";

        var database = coordinate is 3
            ? null
            : "graph";

        // Act
        var error = Record.Exception(() => new GraphStoreAddress(1, provider!, transport!, endpoint!, 3306, database!));

        // Assert
        var nullError = Assert.IsType<ArgumentNullException>(error);
        Assert.Equal(expectedParameter, nullError.ParamName);
    }

    [Theory]
    [InlineData(0, "", "provider")]
    [InlineData(0, " ", "provider")]
    [InlineData(1, "", "transport")]
    [InlineData(1, " ", "transport")]
    [InlineData(2, "", "endpoint")]
    [InlineData(2, " ", "endpoint")]
    public void Constructor_StoreAddress_RejectsBlankNamespaceCoordinatesWithoutNormalizingThem(
        int coordinate,
        string value,
        string expectedParameter
    )
    {
        // Arrange
        var provider = coordinate is 0
            ? value
            : "provider";

        var transport = coordinate is 1
            ? value
            : "tcp";

        var endpoint = coordinate is 2
            ? value
            : "db";

        // Act
        var error = Record.Exception(() => new GraphStoreAddress(1, provider, transport, endpoint, 3306, "graph"));

        // Assert
        var argumentError = Assert.IsType<ArgumentException>(error);
        Assert.Equal(expectedParameter, argumentError.ParamName);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    public void Constructor_CompleteDomain_RejectsMissingDefinitionIdentity(
        string? definition
    )
    {
        // Arrange
        var address = Address();

        // Act
        var error = Record.Exception(() => new GraphReferenceDomain(definition!, address));

        // Assert
        var argumentError = Assert.IsType<ArgumentException>(error, exactMatch: false);
        Assert.Equal("definitionIdentity", argumentError.ParamName);
    }

    [Fact]
    public void Constructor_CompleteDomain_RejectsAnUninitializedStoreValue()
    {
        // Arrange
        var address = default(GraphStoreAddress);

        // Act
        var error = Record.Exception(() => new GraphReferenceDomain("memberships", address));

        // Assert
        var argumentError = Assert.IsType<ArgumentException>(error);
        Assert.Equal("storeAddress", argumentError.ParamName);
    }

    [Fact]
    public void Constructor_BoundGraphConstructor_RejectsNullDomain()
    {
        // Arrange
        GraphReferenceDomain? domain = null;

        // Act
        var error = Record.Exception(() => new GraphReference<int>(domain!, 7));

        // Assert
        var nullError = Assert.IsType<ArgumentNullException>(error);
        Assert.Equal("domain", nullError.ParamName);
    }

    [Fact]
    public void Constructor_BoundGraphConstructor_RetainsNullKeyValidation()
    {
        // Arrange
        var domain = Domain();

        // Act
        var error = Record.Exception(() => new GraphReference<string>(domain, null!));

        // Assert
        var nullError = Assert.IsType<ArgumentNullException>(error);
        Assert.Equal("key", nullError.ParamName);
    }

    private static GraphReferenceDomain Domain(
        int variant = 0
    ) => new(
        variant switch
        {
            1 => "other-definition",
            10 => "MEMBERSHIPS",
            _ => "memberships",
        },
        Address(variant));

    /// <summary>Supplies explicit independent coordinate changes without asking the production comparer.</summary>
    private static GraphStoreAddress Address(
        int variant = 0
    ) => variant switch
    {
        2 => new GraphStoreAddress(2, "provider", "tcp", "db", 3306, "graph"),
        3 => new GraphStoreAddress(1, "other-provider", "tcp", "db", 3306, "graph"),
        4 => new GraphStoreAddress(1, "provider", "socket", "db", 3306, "graph"),
        5 => new GraphStoreAddress(1, "provider", "tcp", "other-db", 3306, "graph"),
        6 => new GraphStoreAddress(1, "provider", "tcp", "db", 3307, "graph"),
        7 => new GraphStoreAddress(1, "provider", "tcp", "db", 3306, "other-graph"),
        8 => new GraphStoreAddress(1, "provider", "tcp", "DB", 3306, "graph"),
        9 => new GraphStoreAddress(1, "provider", "tcp", "db", null, "graph"),
        11 => new GraphStoreAddress(1, "provider", "tcp", "db", 3306, "GRAPH"),
        12 => new GraphStoreAddress(1, "provider", "TCP", "db", 3306, "graph"),
        13 => new GraphStoreAddress(1, "PROVIDER", "tcp", "db", 3306, "graph"),
        _ => new GraphStoreAddress(1, "provider", "tcp", "db", 3306, "graph"),
    };

    /// <summary>Detects accidental key equality or hashing before an incompatible graph domain is rejected.</summary>
    private sealed class ThrowingStringComparer : IEqualityComparer<string>
    {
        internal int EqualsCalls { get; private set; }
        internal int HashCalls { get; private set; }

        public bool Equals(
            string? x,
            string? y
        )
        {
            EqualsCalls++;
            throw new InvalidOperationException("An incompatible domain must reject before comparing keys.");
        }

        public int GetHashCode(
            string obj
        )
        {
            HashCalls++;
            throw new InvalidOperationException("Domain equality must not hash a key.");
        }
    }

    /// <summary>Forces a real collision to verify that hashes are never used as complete identity.</summary>
    private sealed class ConstantHashComparer : IEqualityComparer<int>
    {
        public bool Equals(
            int x,
            int y
        ) => x == y;

        public int GetHashCode(
            int obj
        ) => 0;
    }
}
