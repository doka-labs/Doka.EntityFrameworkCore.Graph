namespace Doka.Graph.Tests;

public sealed partial class GraphOrderedIndexTests
{
    [Fact]
    public void TryPredecessor_MissingRequiredNeighborReference_IsDistinctFromNoNeighbor()
    {
        // Arrange
        var index = Seed();

        // Act
        var absentNeighbor = index.TryPredecessor(Node(2), out _, CancellationToken.None);
        var missingReference = Record.Exception(() => index.TryPredecessor(Node(99), out _, CancellationToken.None));

        // Assert
        Assert.False(absentNeighbor);
        Assert.IsType<KeyNotFoundException>(missingReference);
    }
}
