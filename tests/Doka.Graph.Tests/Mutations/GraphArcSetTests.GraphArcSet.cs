namespace Doka.Graph.Tests;

public sealed partial class GraphArcSetTests
{
    [Fact]
    public void GraphArcSet_DefaultSet_IsEmpty()
    {
        // Arrange
        var arcs = default(GraphArcSet);

        // Act
        var count = arcs.Count;

        // Assert
        Assert.Equal(0, count);
    }
}
