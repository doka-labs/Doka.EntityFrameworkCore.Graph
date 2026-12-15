namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphScalabilityTests
{
    /// <summary>A Host-supplied reader cannot certify the native named-original index.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task LongCountAsync_NamedOriginalIndex_RequiresTheGenuineCatalogReader(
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

        var interceptor = new SuppressedIndexInventory();
        await using var host = database.CreateContext(interceptor: interceptor);
        await host.Database.OpenConnectionAsync(cancellationToken);
        await GraphScalabilityWorkload.SeedAsync(host, 2, postgres: false, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var graph = host
            .Graph<GraphScalabilityAccess>()
            .InGraph(1L)
            .Structural();

        await graph
            .Maintenance()
            .RebuildAsync(cancellationToken);

        interceptor.Enabled = true;

        // Act
        var failure = await Record.ExceptionAsync(() => graph
            .IncomingNeighborsOf(3L)
            .LongCountAsync(cancellationToken));

        // Assert
        Assert.True(interceptor.Observed);
        Assert.Equal(
            GraphQueryFailureReason.QualificationUndetermined,
            Assert.IsType<GraphQueryException>(failure)
                .Reason);

        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
