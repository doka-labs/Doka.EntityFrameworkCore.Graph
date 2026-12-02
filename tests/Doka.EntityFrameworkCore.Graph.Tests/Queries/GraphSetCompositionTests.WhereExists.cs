namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphSetCompositionTests
{
    [Fact]
    public void WhereExists_CorrelatedExists_PreservesOriginAndMatchesCompleteResourceIdentity()
    {
        // Arrange
        var graph = new GraphReference<int>(7);
        var raw = new[] { new NativeNode(1, 3), new NativeNode(2, 3), new NativeNode(1, 4) }.AsQueryable();
        var outer = GraphQueryRelation.Create(
            raw,
            row => new NodeReference<int, ResourceKey>(graph, new ResourceKey(row.Kind, row.Id)));

        var inner = GraphQueryRelation.Create(
            new[] { new NativeNode(2, 3) }.AsQueryable(),
            row => new NodeReference<int, ResourceKey>(graph, new ResourceKey(row.Kind, row.Id)));

        // Act
        var result = outer
            .WhereExists(
                inner,
                (left, right) => left.Key.Kind == right.Key.Kind && left.Key.Id == right.Key.Id)
            .Query
            .ToArray();

        // Assert
        var selected = Assert.Single(result);
        Assert.Equal(new ResourceKey(2, 3), selected.Key);
        Assert.Equal(graph, selected.Graph);
    }
}
