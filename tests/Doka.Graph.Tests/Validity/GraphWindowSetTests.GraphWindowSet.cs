namespace Doka.Graph.Tests;

public sealed partial class GraphWindowSetTests
{
    [Theory]
    [InlineData(-1)]
    [InlineData(1)]
    public void GraphWindowSet_Indexer_RejectsAnOutOfRangeIndex(
        int index
    )
    {
        // Arrange
        var set = GraphWindowSet.Create([Window(0, 3)]);

        // Act
        var error = Record.Exception(() => set[index]);

        // Assert
        Assert.IsType<IndexOutOfRangeException>(error);
    }
}
