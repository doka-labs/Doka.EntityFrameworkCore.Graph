namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNodeLifecycleTests
{
    /// <summary>Genuine node births do not authorize repairing missing coverage for an existing node.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task AddUsingHostAsync_ExistingNodeCallback_CannotRepairAMissingValidatedCompactMap(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, false, true),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await SeedAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var graph = host
            .Graph<LifecycleGraph>()
            .InGraph(7L)
            .Structural();

        await graph.RebuildAsync(cancellationToken);
        await host.Database.ExecuteSqlRawAsync("DELETE FROM `Life_CompactNode` WHERE `N0` = 1", cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(() => graph
            .Mutations()
            .Node(1L)
            .AddUsingHostAsync(_ => Task.CompletedTask, cancellationToken));

        var maps = await MaintenanceFixture.ScalarAsync(
            host,
            "SELECT COUNT(*) FROM `Life_CompactNode` WHERE `N0` = 1",
            cancellationToken);

        var nodeCount = await host
            .Set<NativeNode>()
            .CountAsync(cancellationToken);

        // Assert
        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(failure)
                .Reason);

        Assert.Equal(0, maps);
        Assert.Equal(3, nodeCount);
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }
}
