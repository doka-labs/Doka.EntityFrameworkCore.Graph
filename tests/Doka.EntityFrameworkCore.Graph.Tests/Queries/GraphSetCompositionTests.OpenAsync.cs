namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphSetCompositionTests
{
    [Fact]
    public async Task OpenAsync_ReachableModifiers_PreserveAccumulatedOutputFiltersInBothOrders()
    {
        // Arrange
        var graph = new GraphReference<int>(7);
        var raw = s_indices1And2And3.AsQueryable();

        GraphReachableQuery<int, int> Root(
            bool include
        )
        {
            var relation = GraphQueryRelation.Create(
                raw.Where(key => include || key != 1),
                key => new NodeReference<int, int>(graph, key));

            var connections = GraphQueryRelation.Create(
                raw.Where(key => include || key != 1),
                key => new GraphConnection<int, int>(new NodeReference<int, int>(graph, key), key == 2));

            return new GraphReachableQuery<int, int>(
                Plan(relation),
                new UnusedEntities(),
                Root,
                () => new GraphQuery<GraphConnection<int, int>>(Plan(connections)));
        }

        var query = Root(false)
            .Where(node => node.Key != 2)
            .IncludingAnchor()
            .Where(node => node.Key < 3)
            .SelectConnections();

        var reversed = Root(false)
            .IncludingAnchor()
            .Where(node => node.Key != 2)
            .Where(node => node.Key < 3)
            .SelectConnections();

        await using var context = new GraphQueryReadContext(new GraphQueryOptions(), CancellationToken.None);

        // Act
        var actual = (await query.OpenAsync(context, CancellationToken.None)).Query.ToArray();
        var reverseActual = (await reversed.OpenAsync(context, CancellationToken.None)).Query.ToArray();

        // Assert
        Assert.Equal(
            1,
            Assert.Single(actual)
                .Node.Key);

        Assert.False(actual[0].IsDirect);
        Assert.Equal(actual, reverseActual);
    }

    [Fact]
    public async Task OpenAsync_ConnectionSelfPairModifier_PreservesPriorOutputPredicates()
    {
        // Arrange
        var graph = new GraphReference<int>(7);
        var raw = s_indices1And2And3.AsQueryable();

        GraphConnectionQuery<int, int> Root(
            GraphSelfPairs selfPairs
        )
        {
            var include = selfPairs is GraphSelfPairs.All;
            var relation = GraphQueryRelation.Create(
                raw.Where(key => include || key != 1),
                key => new GraphConnectionPair<int, int>(
                    new NodeReference<int, int>(graph, 1),
                    new NodeReference<int, int>(graph, key),
                    key == 2));

            return new GraphConnectionQuery<int, int>(Plan(relation), selfPairs, Root);
        }

        var query = Root(GraphSelfPairs.Excluded)
            .Where(pair => pair.Target.Key != 2)
            .IncludingSelfPairs()
            .Where(pair => pair.Target.Key < 3);

        await using var context = new GraphQueryReadContext(new GraphQueryOptions(), CancellationToken.None);

        // Act
        var actual = (await query.OpenAsync(context, CancellationToken.None)).Query.ToArray();

        // Assert
        var pair = Assert.Single(actual);
        Assert.Equal(1, pair.Source.Key);
        Assert.Equal(1, pair.Target.Key);
    }
}
