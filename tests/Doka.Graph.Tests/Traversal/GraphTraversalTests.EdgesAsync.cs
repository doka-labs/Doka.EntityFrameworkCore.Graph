namespace Doka.Graph.Tests;

public sealed partial class GraphTraversalTests
{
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
}
