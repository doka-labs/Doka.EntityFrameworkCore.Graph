namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphCostExecutionTests
{
    /// <summary>Maintains explicit unknown exploration, exact budget faults and original cancellation tokens.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ExploreMinimumAsync_BudgetAndCancellation_DoNotBecomeNegativeProofsOrLeakedResources(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await SeedAsync(host, cancellationToken);
        await host.Database.ExecuteSqlRawAsync(
            "INSERT INTO `CostEdges` (`Id`,`FromId`,`ToId`) VALUES (1,1,2)",
            cancellationToken);

        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var scope = host
            .Graph<CostGraph>()
            .InGraph(7L)
            .Structural()
            .WithQueryOptions(new GraphQueryOptions { MaxExaminedTransitions = 0 });

        var query = scope
            .WithCosts(s_longCosts)
            .PathsBetween(1, 2);

        using var canceled = new CancellationTokenSource();
        await canceled.CancelAsync();
        using var observation = database.Probe.Observe();

        // Act
        var explored = await query.ExploreMinimumAsync(cancellationToken);
        await Assert.ThrowsAsync<GraphBudgetExceededException>(() => query.MinimumAsync(cancellationToken));
        var cancellation =
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => query.MinimumAsync(canceled.Token));

        // Assert
        Assert.False(explored.IsComplete);
        Assert.Null(explored.ProvenResult);
        Assert.Null(explored.Candidate);
        Assert.Equal(canceled.Token, cancellation.CancellationToken);
        AssertOwnership(database, host, transaction);
    }
}
