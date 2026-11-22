namespace Doka.Graph.Tests;

/// <summary>Checks structural traversal against independently evaluated finite relation algebra.</summary>
public sealed class GraphTraversalTests
{
    // WHY: These literal inputs are only read or copied; sharing avoids per-case array allocations.
    private static readonly string[] s_namedNodes = ["User", "Group", "Root"];
    private static readonly int[] s_nodeSeven = [7];
    private static readonly int[] s_nodeZero = [0];
    private static readonly int[] s_nodesZeroOne = [0, 1];
    private static readonly int[] s_nodesZeroOneTwo = [0, 1, 2];
    private static readonly int[] s_nodesZeroOneTwoThree = [0, 1, 2, 3];
    private static readonly string[] s_userNode = ["User"];

    public static TheoryData<int, GraphKind, int, int> ReachabilityCases { get; }
        = CreateCases();

    [Theory]
    [MemberData(nameof(ReachabilityCases))]
    public async Task ReachableAsync_ReachableSets_MatchIndependentTransitiveClosure(
        int mask,
        GraphKind kind,
        int rawDirection,
        int start
    )
    {
        // Arrange
        var direction = (GraphTraversalDirection)rawDirection;
        var edges = BuildEdges(mask, kind);
        var expected = Closure(edges, direction);
        var source = new GraphReadSourceFixture<int>(
            s_nodesZeroOneTwo,
            edges,
            new GraphRules(kind, true, true));

        var traversal = new GraphTraversal<string, int, int>(source);

        // Act
        var actual = await traversal.ReachableAsync(
            start,
            direction,
            includeAnchor: false,
            outputPredicate: null,
            options: null,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        var keys = NodeKeys(actual);
        Assert.Equal(actual.Count, keys.Count);

        for (var target = 0; target < 3; target++)
        {
            Assert.Equal(target != start && expected[start, target], keys.Contains(target));
        }

        Assert.Equal(1, source.InspectCalls);
        Assert.Equal(0, source.LiveCursors);
        Assert.False(source.ReaderOpen);
    }

    [Fact]
    public async Task ReachableAsync_OutputFiltering_DoesNotRemoveAnIntermediateNode()
    {
        // Arrange
        var source = Chain();
        var traversal = new GraphTraversal<string, int, int>(source);

        // Act
        var values = await traversal.ReachableAsync(
            0,
            outputPredicate: static key => key == 2,
            direction: GraphTraversalDirection.Forward,
            includeAnchor: false,
            options: null,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(
            2,
            Assert.Single(values)
                .Key);

        Assert.Equal(1, source.InspectCalls);
        Assert.Equal(3, source.OpenCalls);
    }

    [Fact]
    public async Task ReachableAsync_ExcludingAnchorFromOutput_DoesNotStopItsExpansionOrReintroduceItThroughACycle()
    {
        // Arrange
        var source = new GraphReadSourceFixture<int>(
            s_nodesZeroOne,
            new[] { new TestEdge<int>(1, 0, 1), new TestEdge<int>(2, 1, 0) });

        var traversal = new GraphTraversal<string, int, int>(source);

        // Act
        var values = await traversal.ReachableAsync(
            0,
            direction: GraphTraversalDirection.Forward,
            includeAnchor: false,
            outputPredicate: null,
            options: null,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(
            1,
            Assert.Single(values)
                .Key);

        Assert.Equal(2, source.OpenCalls);
    }

    [Fact]
    public async Task ReachableAsync_ExplicitAnchorInclusion_PreservesAnIsolatedExistingNode()
    {
        // Arrange
        var source = new GraphReadSourceFixture<int>(s_nodeSeven, Array.Empty<TestEdge<int>>());
        var traversal = new GraphTraversal<string, int, int>(source);

        // Act
        var values = await traversal.ReachableAsync(
            7,
            includeAnchor: true,
            direction: GraphTraversalDirection.Forward,
            outputPredicate: null,
            options: null,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(
            7,
            Assert.Single(values)
                .Key);
    }

    [Fact]
    public async Task CanReachAsync_MissingTarget_IsAReferenceFailureEvenWhenStartIsExcluded()
    {
        // Arrange
        var source = new GraphReadSourceFixture<int>(s_nodeZero, Array.Empty<TestEdge<int>>());
        source.Exclude(0);
        var traversal = new GraphTraversal<string, int, int>(source);

        // Act
        var failure = await Record.ExceptionAsync(async () =>
            await traversal.CanReachAsync(
                0,
                9,
                direction: GraphTraversalDirection.Forward,
                options: null,
                cancellationToken: TestContext.Current.CancellationToken));

        // Assert
        var reference = Assert.IsType<GraphReferenceException>(failure);
        Assert.Equal(GraphReferenceRole.Node, reference.Role);
        Assert.Equal(2, source.InspectCalls);
        Assert.Equal(0, source.OpenCalls);
    }

    [Fact]
    public async Task ReachableAsync_EmptyOutputPredicate_DoesNotHideMissingAnchor()
    {
        // Arrange
        var source = new GraphReadSourceFixture<int>(s_nodeZero, Array.Empty<TestEdge<int>>());
        var traversal = new GraphTraversal<string, int, int>(source);

        // Act
        var failure = await Record.ExceptionAsync(async () =>
            await traversal.ReachableAsync(
                9,
                outputPredicate: static _ => false,
                direction: GraphTraversalDirection.Forward,
                includeAnchor: false,
                options: null,
                cancellationToken: TestContext.Current.CancellationToken));

        // Assert
        Assert.IsType<GraphReferenceException>(failure);
        Assert.Equal(0, source.OpenCalls);
    }

    [Fact]
    public async Task CanReachAsync_NodeAdmission_PrunesTraversalWithoutPerNeighborInspection()
    {
        // Arrange
        var source = Chain();
        source.Exclude(1);
        var traversal = new GraphTraversal<string, int, int>(source);

        // Act
        var reachable = await traversal.CanReachAsync(
            0,
            2,
            direction: GraphTraversalDirection.Forward,
            options: null,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.False(reachable);
        Assert.Equal(2, source.InspectCalls);
        Assert.Equal(1, source.OpenCalls);
    }

    [Fact]
    public async Task CanReachAsync_EdgeAdmission_PrunesTraversal()
    {
        // Arrange
        var source = new GraphReadSourceFixture<int>(
            s_nodesZeroOneTwo,
            new[] { new TestEdge<int>(1, 0, 1, IsAdmitted: false), new TestEdge<int>(2, 1, 2) });

        var traversal = new GraphTraversal<string, int, int>(source);

        // Act
        var reachable = await traversal.CanReachAsync(
            0,
            2,
            direction: GraphTraversalDirection.Forward,
            options: null,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.False(reachable);
        Assert.Equal(1, source.OpenCalls);
    }

    [Fact]
    public async Task ReachableAsync_NativeQualifiedAliases_ProduceCanonicalOutputAndOneVisitedIdentity()
    {
        // Arrange
        var source = new GraphReadSourceFixture<string>(
            s_namedNodes,
            new[]
            {
                new TestEdge<string>(1, "user", "GROUP"),
                new TestEdge<string>(2, "group", "root"),
                new TestEdge<string>(3, "ROOT", "USER"),
            },
            comparer: StringComparer.OrdinalIgnoreCase);

        var traversal = new GraphTraversal<string, string, int>(source);

        // Act
        var values = await traversal.ReachableAsync(
            "USER",
            direction: GraphTraversalDirection.Forward,
            includeAnchor: false,
            outputPredicate: null,
            options: null,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Collection(values, value => Assert.Equal("Group", value.Key), value => Assert.Equal("Root", value.Key));
        Assert.Equal(1, source.InspectCalls);
        Assert.Equal(3, source.OpenCalls);
    }

    [Fact]
    public async Task CanReachAsync_Reflexivity_NeedsNoStoredEdgeOrRetainedSearchRecord()
    {
        // Arrange
        var source = new GraphReadSourceFixture<string>(
            s_userNode,
            Array.Empty<TestEdge<string>>(),
            comparer: StringComparer.OrdinalIgnoreCase);

        var traversal = new GraphTraversal<string, string, int>(source);
        var options = new GraphQueryOptions
        {
            MaxRetainedSearchStates = 0,
            MaxExaminedTransitions = 0,
        };

        // Act
        var reachable = await traversal.CanReachAsync(
            "USER",
            "user",
            options: options,
            direction: GraphTraversalDirection.Forward,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.True(reachable);
        Assert.Equal(0, source.OpenCalls);
        Assert.Equal(0, source.LastExecution!.RetainedRecords);
    }

    [Fact]
    public async Task NeighborsAsync_DirectNeighbors_RemainDistinctAcrossParallelOppositeUndirectedAndSelfEdges()
    {
        // Arrange
        var source = MixedDirectSource();
        var traversal = new GraphTraversal<string, int, int>(source);

        // Act
        var values = await traversal.NeighborsAsync(
            0,
            direction: GraphTraversalDirection.Forward,
            outputPredicate: null,
            options: null,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(
            [0, 1, 2],
            NodeKeys(values));

        Assert.Equal(1, source.OpenCalls);
        Assert.Equal(1, source.InspectCalls);
    }

    [Theory]
    [InlineData(0, 1, 2, 4, 5)]
    [InlineData(1, 3, 4, 5, 6)]
    public async Task EdgesAsync_DirectEdges_RetainIndependentOriginalIdentitiesAndStoredEndpointOrder(
        int rawDirection,
        int first,
        int second,
        int third,
        int fourth
    )
    {
        // Arrange
        var direction = (GraphTraversalDirection)rawDirection;
        var source = MixedDirectSource();
        var traversal = new GraphTraversal<string, int, int>(source);
        var expected = new HashSet<int>
        {
            first,
            second,
            third,
            fourth,
        };

        // Act
        var values = await traversal.EdgesAsync(
            0,
            direction,
            outputPredicate: null,
            options: null,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        var actual = new HashSet<int>();

        // WHY: Read the live indexed batch directly while collecting the emitted original identities.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < values.Count; index++)
        {
            actual.Add(values[index].Key);
        }

        Assert.Equal(expected, actual);
        Assert.Equal(4, values.Count);
        Assert.Equal(1, source.OpenCalls);
    }

    [Fact]
    public async Task CanReachAsync_InvalidStoredKind_CannotBeHiddenByAnExcludedEdge()
    {
        // Arrange
        var source = new GraphReadSourceFixture<int>(
            s_nodesZeroOne,
            new[] { new TestEdge<int>(1, 0, 1, EdgeKind.Undirected, false) },
            new GraphRules(GraphKind.Directed));

        var traversal = new GraphTraversal<string, int, int>(source);

        // Act
        var failure = await Record.ExceptionAsync(async () =>
            await traversal.CanReachAsync(
                0,
                1,
                direction: GraphTraversalDirection.Forward,
                options: null,
                cancellationToken: TestContext.Current.CancellationToken));

        // Assert
        Assert.Equal(
            GraphErrorCode.InvalidData,
            Assert.IsType<GraphException>(failure)
                .Code);

        Assert.Equal(
            "The edge kind is not permitted by the graph definition.",
            Assert.IsType<GraphException>(failure)
                .Message);

        Assert.Equal(0, source.LiveCursors);
    }

    [Fact]
    public async Task ReachableAsync_HighDegreeReads_StayBoundedWithoutNeighborInspectionQueries()
    {
        // Arrange
        var nodes = new int[101];
        var edges = new TestEdge<int>[100];

        for (var index = 0; index < nodes.Length; index++)
        {
            nodes[index] = index;

            if (index > 0)
            {
                edges[index - 1] = new TestEdge<int>(index, 0, index);
            }
        }

        var source = new GraphReadSourceFixture<int>(nodes, edges) { BatchSize = 3 };
        var traversal = new GraphTraversal<string, int, int>(source);

        // Act
        var values = await traversal.ReachableAsync(
            0,
            direction: GraphTraversalDirection.Forward,
            includeAnchor: false,
            outputPredicate: null,
            options: null,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(100, values.Count);
        Assert.Equal(3, source.LargestBatch);
        Assert.Equal(1, source.InspectCalls);
        Assert.Equal(101, source.OpenCalls);
        Assert.False(source.ReaderOpen);
    }

    [Fact]
    public async Task ReachableAsync_ReturnedSets_RemainStableAfterBuffersClearAndLaterQueriesRun()
    {
        // Arrange
        var source = Chain();
        var traversal = new GraphTraversal<string, int, int>(source);

        // Act
        var first = await traversal.ReachableAsync(
            0,
            direction: GraphTraversalDirection.Forward,
            includeAnchor: false,
            outputPredicate: null,
            options: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var second = await traversal.ReachableAsync(
            2,
            direction: GraphTraversalDirection.Forward,
            includeAnchor: false,
            outputPredicate: null,
            options: null,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Collection(first, value => Assert.Equal(1, value.Key), value => Assert.Equal(2, value.Key));
        Assert.Empty(second);
    }

    [Fact]
    public async Task
        EdgesAsync_DirectEdgeDeduplication_ConsumesQualifiedIdentityWithoutCollapsingDistinctParallelEdges()
    {
        // Arrange
        var comparer = new QualifiedTestEdgeComparer();
        var source = new GraphReadSourceFixture<int>(
            s_nodesZeroOne,
            new[] { new TestEdge<int>(1, 0, 1), new TestEdge<int>(101, 0, 1), new TestEdge<int>(2, 0, 1) },
            edgeComparer: comparer);

        var traversal = new GraphTraversal<string, int, int>(source);

        // Act
        var values = await traversal.EdgesAsync(
            0,
            direction: GraphTraversalDirection.Forward,
            outputPredicate: null,
            options: null,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        var equivalentOriginals = 0;
        var independentOriginals = 0;

        // WHY: Inspect the live indexed batch directly while counting comparer-equivalent originals.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < values.Count; index++)
        {
            equivalentOriginals += comparer.Equals(values[index].Key, 1)
                ? 1
                : 0;

            independentOriginals += comparer.Equals(values[index].Key, 2)
                ? 1
                : 0;
        }

        Assert.Equal(2, values.Count);
        Assert.Equal(1, equivalentOriginals);
        Assert.Equal(1, independentOriginals);
    }

    internal static GraphReadSourceFixture<int> Chain() => new(
        s_nodesZeroOneTwo,
        new[] { new TestEdge<int>(1, 0, 1), new TestEdge<int>(2, 1, 2) }) { BatchSize = 1 };

    internal static List<TestEdge<int>> BuildEdges(
        int mask,
        GraphKind kind
    )
    {
        var edges = new List<TestEdge<int>>();
        var bit = 0;

        for (var source = 0; source < 3; source++)
        {
            for (var target = 0; target < 3; target++)
            {
                if (kind is GraphKind.Undirected
                    || (kind is GraphKind.Mixed && source == target))
                {
                    continue;
                }

                if ((mask & (1 << bit++)) != 0)
                {
                    edges.Add(new TestEdge<int>(bit, source, target));
                }
            }
        }

        if (kind is GraphKind.Undirected or GraphKind.Mixed)
        {
            for (var source = 0; source < 3; source++)
            {
                for (var target = kind is GraphKind.Mixed
                        ? source + 1
                        : source;
                    target < 3;
                    target++)
                {
                    if ((mask & (1 << bit++)) != 0)
                    {
                        edges.Add(new TestEdge<int>(bit, source, target, EdgeKind.Undirected));
                    }
                }
            }
        }

        return edges;
    }

    internal static bool[,] Closure(
        IReadOnlyList<TestEdge<int>> edges,
        GraphTraversalDirection direction
    )
    {
        var relation = new bool[3, 3];

        for (var node = 0; node < 3; node++)
        {
            relation[node, node] = true;
        }

        // WHY: Read indexed edges directly while initializing the independent traversal relation.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < edges.Count; index++)
        {
            var edge = edges[index];
            var reverse = direction is GraphTraversalDirection.Reverse;
            relation[reverse
                    ? edge.Target
                    : edge.Source,
                reverse
                    ? edge.Source
                    : edge.Target] = true;

            if (edge.Kind is EdgeKind.Undirected)
            {
                relation[edge.Source, edge.Target] = true;
                relation[edge.Target, edge.Source] = true;
            }
        }

        for (var pivot = 0; pivot < 3; pivot++)
        {
            for (var source = 0; source < 3; source++)
            {
                for (var target = 0; target < 3; target++)
                {
                    relation[source, target] |= relation[source, pivot] && relation[pivot, target];
                }
            }
        }

        return relation;
    }

    private static HashSet<int> NodeKeys(
        IReadOnlyList<NodeReference<string, int>> nodes
    )
    {
        var keys = new HashSet<int>();

        // WHY: Read the indexed node batch directly while collecting its canonical keys.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < nodes.Count; index++)
        {
            keys.Add(nodes[index].Key);
        }

        return keys;
    }

    private static TheoryData<int, GraphKind, int, int> CreateCases()
    {
        var cases = new TheoryData<int, GraphKind, int, int>();

        foreach (var kind in new[] { GraphKind.Directed, GraphKind.Undirected, GraphKind.Mixed })
        {
            var combinations = kind is GraphKind.Undirected
                ? 64
                : 512;

            for (var mask = 0; mask < combinations; mask++)
            {
                for (var direction = 0; direction < 2; direction++)
                {
                    for (var start = 0; start < 3; start++)
                    {
                        cases.Add(mask, kind, direction, start);
                    }
                }
            }
        }

        return cases;
    }

    private static GraphReadSourceFixture<int> MixedDirectSource() => new(
        s_nodesZeroOneTwoThree,
        new[]
        {
            new TestEdge<int>(1, 0, 1),
            new TestEdge<int>(2, 0, 1),
            new TestEdge<int>(3, 1, 0),
            new TestEdge<int>(4, 2, 0, EdgeKind.Undirected),
            new TestEdge<int>(5, 0, 0, EdgeKind.Undirected),
            new TestEdge<int>(6, 3, 0),
        },
        new GraphRules(GraphKind.Mixed, true, true));

    /// <summary>Models qualified identity aliases only; it makes no database-collation claim.</summary>
    private sealed class QualifiedTestEdgeComparer : IEqualityComparer<int>
    {
        public bool Equals(
            int x,
            int y
        ) => x % 100 == y % 100;

        public int GetHashCode(
            int obj
        ) => obj % 100;
    }
}
