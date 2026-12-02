namespace Doka.Graph.Tests;

public sealed partial class GraphTraversalTests
{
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
}
