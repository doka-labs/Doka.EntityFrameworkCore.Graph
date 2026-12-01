namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphWorksetConventionTests
{
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task CanReachAsync_NativeRecursiveHeader_DecodesAnswersIndependentlyOfHostBooleanConverter(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            static _ => { },
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = CreateContext(database);
        await SeedAsync(context, cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var graph = context
            .Graph<ConventionGraph>()
            .InGraph(7)
            .Structural();

        using var observation = database.Probe.Observe();

        // Act
        var reachable = await graph.CanReachAsync(1, 12, cancellationToken);
        var unreachable = await graph.CanReachAsync(12, 1, cancellationToken);

        // Assert
        Assert.True(reachable);
        Assert.False(unreachable);
        Assert.Contains(
            database.Probe.Commands,
            command => command.Sql.Contains(
                "WITH RECURSIVE",
                StringComparison.OrdinalIgnoreCase));

        Assert.Same(transaction, context.Database.CurrentTransaction);
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
