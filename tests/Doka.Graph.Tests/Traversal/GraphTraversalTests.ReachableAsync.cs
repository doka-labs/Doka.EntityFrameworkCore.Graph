namespace Doka.Graph.Tests;

public sealed partial class GraphTraversalTests
{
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
}
