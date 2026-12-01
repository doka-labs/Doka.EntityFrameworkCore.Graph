namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphSetCompositionTests
{
    [Fact]
    public async Task Describe_MetadataDescription_AppliesTheSamePipelineWithoutOpeningTheNativeRead()
    {
        // Arrange
        var rows = new[] { new NativeNode(2, 3), new NativeNode(1, 3), new NativeNode(1, 2) }.AsQueryable();
        Expression<Func<NativeNode, int>> kind = row => row.Kind;
        Expression<Func<NativeNode, int>> id = row => row.Id;
        var relation = GraphQueryRelation.Create(
            rows,
            row => row,
            [new GraphQueryOrder(kind, false), new GraphQueryOrder(id, false)]);

        var opens = 0;
        var plan = new GraphQueryPlan<NativeNode>(
            new GraphQueryOptions(),
            relation,
            rows.Provider,
            "metadata-test",
            [],
            () => { },
            _ => GraphSupport.Supported,
            (_, _) =>
            {
                opens++;

                return ValueTask.FromResult(relation);
            },
            describe: () => relation);

        var query = new GraphQuery<NativeNode>(plan)
            .Where(row => row.Id > 2)
            .OrderByDescending(row => row.Kind)
            .Select(row => row.Kind);

        await using var context = new GraphQueryReadContext(new GraphQueryOptions(), CancellationToken.None);

        // Act
        var description = query.Plan.Describe();
        var opensAfterDescription = opens;
        var opened = await query.OpenAsync(context, CancellationToken.None);

        // Assert
        Assert.Equal(0, opensAfterDescription);
        Assert.Equal(1, opens);
        Assert.Equal([2, 1], description.Query.ToArray());
        Assert.Equal(description.Query.ToArray(), opened.Query.ToArray());
        Assert.Equal(description.RawOrder.Count, opened.RawOrder.Count);
        Assert.True(description.HasStableIdentity);
    }
}
