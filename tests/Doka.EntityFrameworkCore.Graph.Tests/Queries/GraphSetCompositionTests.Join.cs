namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphSetCompositionTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Join_ConstructorKey_JoinTranslatesAllCoordinatesWithoutRecordObjectEquality(
        bool boxed
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(MappingDefinitions.ConfigureBasic);
        var relation = GraphQueryRelation.Create(context.Set<BasicNode>(), row => row);

        // Act
        var joined = boxed
            ? relation.Join(
                context.Set<BasicNode>(),
                row => new ResourceKey(row.Rank, (int)row.Id),
                row => (object)new ResourceKey(row.Rank, (int)row.Id),
                (left, right) => new
                {
                    Left = left.StorageId,
                    Right = right.StorageId,
                })
            : relation.Join(
                context.Set<BasicNode>(),
                row => new ResourceKey(row.Rank, (int)row.Id),
                row => new ResourceKey(row.Rank, (int)row.Id),
                (left, right) => new
                {
                    Left = left.StorageId,
                    Right = right.StorageId,
                });

        var sql = joined.Query.ToQueryString();
        var graph = new GraphReference<int>(7);
        var raw = new[] { new NativeNode(2, 3), new NativeNode(1, 3), new NativeNode(2, 4) }.AsQueryable();
        var memory = GraphQueryRelation.Create(
            raw,
            row => new NodeReference<int, ResourceKey>(graph, new ResourceKey(row.Kind, row.Id)));

        var selected = memory
            .Join(
                new[] { new HostRow(2, 3, "matched") }.AsQueryable(),
                node => node.Key,
                row => new ResourceKey(row.Kind, row.Id),
                (_, row) => row.Name)
            .Query
            .ToArray();

        // Assert
        Assert.Contains("`Rank` =", sql, StringComparison.Ordinal);
        Assert.Contains("`Id`", sql, StringComparison.Ordinal);
        Assert.DoesNotContain(nameof(ResourceKey), sql, StringComparison.Ordinal);
        Assert.Equal(["matched"], selected);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public void Join_HostGroupProjection_KeepsItsActualInputShapeDuringComposition()
    {
        // Arrange
        var graph = new GraphReference<int>(7);
        var rows = new[] { new NativeNode(2, 3), new NativeNode(1, 3) }.AsQueryable();
        var relation = GraphQueryRelation.Create(
            rows,
            row => new NodeReference<int, ResourceKey>(graph, new ResourceKey(row.Kind, row.Id)));

        var host = new[] { new HostRow(2, 3, "first"), new HostRow(2, 4, "second") }
            .AsQueryable()
            .GroupBy(row => row.Kind)
            .Select(group => new
            {
                Kind = group.Key,
                Count = group.Count(),
            });

        // Act
        var result = relation
            .Join(
                host,
                node => node.Key.Kind,
                group => group.Kind,
                (node, group) => new
                {
                    node.Key.Id,
                    group.Count,
                })
            .Query
            .ToArray();

        // Assert
        var item = Assert.Single(result);
        Assert.Equal(3, item.Id);
        Assert.Equal(2, item.Count);
    }
}
