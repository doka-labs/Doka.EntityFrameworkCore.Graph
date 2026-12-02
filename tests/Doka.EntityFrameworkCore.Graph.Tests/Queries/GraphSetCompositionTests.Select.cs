namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphSetCompositionTests
{
    [Fact]
    public void Select_ProjectedReference_FilterPreservesIntermediateRowsAndExpandsCompleteKeyMembers()
    {
        // Arrange
        var graph = new GraphReference<int>(7);
        var rows = new[] { new NativeNode(1, 3), new NativeNode(2, 3), new NativeNode(1, 4) }.AsQueryable();
        var relation = GraphQueryRelation.Create(
            rows,
            row => new NodeReference<int, ResourceKey>(graph, new ResourceKey(row.Kind, row.Id)));

        // Act
        var result = relation
            .Where(node => node.Key.Kind == 2 && node.Key.Id == 3)
            .Select(node => node.Key.Id)
            .Query
            .ToArray();

        // Assert
        Assert.Equal([3], result);
        Assert.DoesNotContain(
            "NodeReference",
            relation
                .Where(node => node.Key.Kind == 2)
                .Raw
                .Expression
                .ToString());

        Assert.Equal(3, rows.Count());
    }

    [Fact]
    public void Select_OrderedProjection_CompletesNonuniqueOrderBeforeThenbyAndRetainsHiddenIdentity()
    {
        // Arrange
        var rows = new[] { new NativeNode(2, 1), new NativeNode(1, 2), new NativeNode(1, 1) }.AsQueryable();
        Expression<Func<NativeNode, int>> kind = row => row.Kind;
        Expression<Func<NativeNode, int>> id = row => row.Id;
        var relation = GraphQueryRelation.Create(
            rows,
            row => new ResourceKey(row.Kind, row.Id),
            [new GraphQueryOrder(kind, false), new GraphQueryOrder(id, false)]);

        // Act
        var ordered = relation
            .Order((Expression<Func<ResourceKey, int>>)(key => key.Id), true, false)
            .Order((Expression<Func<ResourceKey, int>>)(key => key.Kind), true, true)
            .Select(key => key.Id);

        var result = ordered.Query.ToArray();

        // Assert
        Assert.Equal([2, 1, 1], result);
        Assert.Equal(4, ordered.RawOrder.Count);
        Assert.True(ordered.RawOrder[0].Descending);
        Assert.True(ordered.RawOrder[1].Descending);
        Assert.False(ordered.RawOrder[2].Descending);
        Assert.False(ordered.RawOrder[3].Descending);
    }

    [Fact]
    public void Select_DefaultOrder_AppliesAtMaterializationWithoutChangingTheCompositionRoot()
    {
        // Arrange
        var rows = new[] { new NativeNode(2, 1), new NativeNode(1, 2) }.AsQueryable();
        Expression<Func<NativeNode, int>> kind = row => row.Kind;
        Expression<Func<NativeNode, int>> id = row => row.Id;
        var identity = new GraphQueryOrder(id, false);
        var relation = GraphQueryRelation.Create(
            rows,
            row => row,
            [identity],
            [new GraphQueryOrder(kind, false), identity]);

        // Act
        var original = relation
            .Query
            .Select(row => row.Id)
            .ToArray();

        var explicitOrder = relation
            .Order((Expression<Func<NativeNode, int>>)(_ => 0), false, false)
            .Query
            .Select(row => row.Id)
            .ToArray();

        // Assert
        Assert.Equal([2, 1], original);
        Assert.Equal([1, 2], explicitOrder);
        Assert.Same(kind, relation.RawOrder[0].Key);
        Assert.DoesNotContain(nameof(Queryable.OrderBy), relation.Raw.Expression.ToString());
    }

    [Fact]
    public void Select_Join_ExpandsReferenceKeyAndProjectionBeforeNativeResultFilter()
    {
        // Arrange
        var graph = new GraphReference<int>(7);
        var rows = new[] { new NativeNode(2, 3), new NativeNode(1, 3) }.AsQueryable();
        var relation = GraphQueryRelation.Create(
            rows,
            row => new NodeReference<int, ResourceKey>(graph, new ResourceKey(row.Kind, row.Id)));

        var host = new[] { new HostRow(2, 3, "selected"), new HostRow(1, 3, "other") }
            .AsQueryable()
            .Select(row => new
            {
                row.Kind,
                row.Id,
                row.Name,
            })
            .Where(row => row.Name != "missing");

        // Act
        var result = relation
            .Join(
                host,
                node => new
                {
                    node.Key.Kind,
                    node.Key.Id,
                },
                row => new
                {
                    row.Kind,
                    row.Id,
                },
                (node, row) => new
                {
                    node.Key,
                    row.Name,
                })
            .Where(row => row.Key.Kind == 2)
            .Select(row => row.Name)
            .Query
            .ToArray();

        // Assert
        Assert.Equal(["selected"], result);
    }
}
