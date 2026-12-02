namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphScalabilityTests
{
    /// <summary>Exercises complete frontier continuation across several bounded original batches.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ToListAsync_FrontierContinuation_KeepsLaterOriginsWithSmallerOriginalIds(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model =>
            {
                GraphScalabilityWorkload.Configure(model, adjacency: true);
                model
                    .Entity<GraphScaleInstance>()
                    .UseStorageEngine("InnoDB");

                model
                    .Entity<GraphScaleNode>()
                    .UseStorageEngine("InnoDB");

                model
                    .Entity<GraphScaleEdge>()
                    .UseStorageEngine("InnoDB");
            },
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await host.Database.OpenConnectionAsync(cancellationToken);
        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        await GraphAdjacencyReadRegressionScenario.PrepareContinuationAsync(
            host,
            adjacency: true,
            cancellationToken);

        var graph = host
            .Graph<GraphScalabilityAccess>()
            .InGraph(1L)
            .Structural();

        // Act
        var pairs = await graph
            .ConnectionsFrom(node => node.Key == 1L || node.Key == 2L)
            .ToListAsync(cancellationToken);

        // Assert
        GraphAdjacencyReadRegressionScenario.AssertContinuation(pairs);
        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
