namespace Doka.Graph.Tests;

public sealed partial class GraphKdIndexTests
{
    [Fact]
    public void Inspect_Inspection_IsBalancedAndPreservesEveryPointExactlyOnce()
    {
        // Arrange
        var index = Create(3, Generate(3, 257));

        // Act
        var nodes = index.Inspect(CancellationToken.None);
        var height = Height(nodes, index.RootOrdinal);

        // Assert
        Assert.Equal(257, nodes.Count);
        Assert.Equal(
            257,
            nodes
                .Select(node => node.Node.Key)
                .Distinct()
                .Count());

        Assert.InRange(height, 1, 9);
        Assert.All(nodes, node => Assert.InRange(node.Axis, 0, 2));
        Assert.Equal(Enumerable.Range(0, nodes.Count), nodes.Select(node => node.Ordinal));
    }
}
