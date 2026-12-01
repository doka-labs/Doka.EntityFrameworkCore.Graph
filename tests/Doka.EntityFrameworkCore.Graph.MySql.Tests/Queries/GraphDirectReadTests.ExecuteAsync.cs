namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphDirectReadTests
{
    [Theory]
    [MemberData(nameof(ReachabilityCases))]
    public async Task ExecuteAsync_DirectReachability_MatchesLiteralCyclesDiamondsAndIsolatedNodes(
        string target,
        long source,
        long destination,
        bool expected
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

        var scope = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural();

        using var observation = database.Probe.Observe();

        // Act
        var reachable = await scope
            .ReachabilityBetween(source, destination)
            .ExecuteAsync(cancellationToken);

        var commands = database.Probe.Commands;

        // Assert
        Assert.Equal(expected, reachable);
        Assert.Contains(commands, command => command.Sql.Contains("NativeNodes", StringComparison.Ordinal));
        Assert.All(commands, command => Assert.Equal(0, command.OpenReadersAtStart));
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }
}
