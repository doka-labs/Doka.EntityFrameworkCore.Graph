namespace Doka.Graph.Tests;

public sealed partial class GraphReferenceTests
{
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
}
