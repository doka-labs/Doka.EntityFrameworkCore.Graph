namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphAdjacencyComparisonTests
{
    /// <summary>Checks native aliases and colliding local identities in independently scoped compact maps.</summary>
    [Theory]
    [MemberData(nameof(LockCases))]
    public async Task CanReachAsync_WideNativeAliases_KeepCollidingLocalNodeAndOriginalKeysInTheirOwnScope(
        string target,
        string layout
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            model => ConfigureWide(model, layout),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await context.Database.OpenConnectionAsync(cancellationToken);
        await SeedWideAsync(context, 2, cancellationToken);
        await context.Database.ExecuteSqlRawAsync(
            "INSERT INTO `WidePhysicalInstances` (`Id`) VALUES (8)",
            cancellationToken);

        var first = WideNodeKey(1)
            .Value;

        var second = WideNodeKey(2)
            .Value;

        var original = WideOriginalKey(1)
            .Value;

        await context.Database.ExecuteSqlInterpolatedAsync(
            $"INSERT INTO `WidePhysicalNodes` (`GraphId`,`Id`) VALUES (8,{first}),(8,{second})",
            cancellationToken);

        await context.Database.ExecuteSqlInterpolatedAsync(
            $"INSERT INTO `WidePhysicalOriginals` (`GraphId`,`Id`,`From`,`To`) VALUES (8,{original},{second},{first})",
            cancellationToken);

        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var firstGraph = context
            .Graph<WidePhysicalGraph>()
            .InGraph(7L);

        var secondGraph = context
            .Graph<WidePhysicalGraph>()
            .InGraph(8L);

        if (layout is not "direct")
        {
            await firstGraph.RebuildAsync(cancellationToken);
            await secondGraph.RebuildAsync(cancellationToken);
        }

        var alias = new NativeCode(
            first
                .ToUpperInvariant()
                .Replace("\u00c9", "E", StringComparison.Ordinal));

        // Act
        var firstForward = await firstGraph.CanReachAsync(alias, WideNodeKey(2), cancellationToken);
        var firstReverse = await firstGraph.CanReachAsync(WideNodeKey(2), alias, cancellationToken);
        var secondForward = await secondGraph.CanReachAsync(alias, WideNodeKey(2), cancellationToken);
        var secondReverse = await secondGraph.CanReachAsync(WideNodeKey(2), alias, cancellationToken);
        var removed = await firstGraph
            .Mutations()
            .Edge(WideOriginalKey(1))
            .RemoveAsync(cancellationToken);

        var remaining = await secondGraph
            .PathsBetween(WideNodeKey(2), alias)
            .ShortestAsync(cancellationToken);

        var rows = await context
            .Set<WidePhysicalOriginal>()
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        // Assert
        Assert.True(firstForward);
        Assert.False(firstReverse);
        Assert.False(secondForward);
        Assert.True(secondReverse);
        Assert.Equal(GraphRemoveOutcome.Removed, removed.Outcome);
        Assert.Equal(
            8L,
            Assert.Single(rows)
                .GraphId);

        var step = Assert.Single(Assert.IsType<GraphPath<long, NativeCode, NativeCode>>(remaining.Path));
        Assert.Equal(WideOriginalKey(1), step.Edge.Key);
        Assert.Equal(8L, step.Edge.Graph.Key);
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
