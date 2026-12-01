namespace Doka.Graph.Tests;

public sealed partial class GraphTraversalTests
{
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
}
