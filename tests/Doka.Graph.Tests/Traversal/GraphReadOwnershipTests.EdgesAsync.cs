namespace Doka.Graph.Tests;

public sealed partial class GraphReadOwnershipTests
{
    [Fact]
    public async Task EdgesAsync_DirectEdgeOutputs_DoNotRetainAnUnusedNodeDiscoveryHistory()
    {
        // Arrange
        var nodes = new int[21];
        var edges = new TestEdge<int>[20];

        for (var index = 0; index < nodes.Length; index++)
        {
            nodes[index] = index;

            if (index > 0)
            {
                edges[index - 1] = new TestEdge<int>(index, 0, index);
            }
        }

        var source = new GraphReadSourceFixture<int>(nodes, edges) { BatchSize = 1 };
        var traversal = new GraphTraversal<string, int, int>(source);
        var options = new GraphQueryOptions { MaxRetainedSearchStates = 44 };

        // Act
        var values = await traversal.EdgesAsync(
            0,
            options: options,
            direction: GraphTraversalDirection.Forward,
            outputPredicate: null,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(20, values.Count);
        Assert.Equal(1, source.OpenCalls);
        Assert.Equal(0, source.LastExecution!.RetainedRecords);
    }
}
