namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphDirectReadTests
{
    [Theory]
    [MemberData(nameof(ShortestPathCases))]
    public async Task ShortestAsync_DirectShortestPaths_MatchIndependentLiteralHopCounts(
        string target,
        long source,
        long destination,
        int expectedHops
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            configure: null,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await SeedLiteralAsync(database, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var query = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural()
            .PathsBetween(source, destination);

        using var observation = database.Probe.Observe();

        // Act
        var result = await query.ShortestAsync(cancellationToken);

        // Assert
        Assert.Equal(
            expectedHops < 0
                ? GraphPathOutcome.NoRoute
                : GraphPathOutcome.Found,
            result.Outcome);

        if (expectedHops < 0)
        {
            Assert.Null(result.Path);
        }
        else
        {
            var path = Assert.IsType<GraphPath<long, long, SimpleEdgeKey<long>>>(result.Path);
            Assert.Equal(expectedHops, path.Count);
            AssertLiteralWitness(path, source, destination);
        }

        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }
}
