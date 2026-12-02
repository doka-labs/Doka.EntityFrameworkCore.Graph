namespace Doka.Graph.Tests;

public sealed partial class GraphReferenceTests
{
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
}
