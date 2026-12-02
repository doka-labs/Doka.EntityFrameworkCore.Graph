namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphAdjacencyIntegrationTests
{
    /// <summary>Reused narrow Host addresses do not replace different canonical node values of the same type.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ShortestAsync_ReusedNarrowHostAnchors_PreserveDistinctCanonicalNodeKeys(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            model =>
            {
                NativeGraphDefinitions.ConfigureScalar(model);
                model.HasGraph<NativeDirectedGraph>(graph => graph.Adjacency(storage => storage
                    .ToTables("NarrowRead_")
                    .CompactNodeReferences()
                    .CompactOriginalReferences()));
            },
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await context.Database.OpenConnectionAsync(cancellationToken);
        await MaintenanceFixture.ExecuteAsync(
            context,
            """
            INSERT INTO `NativeGraphs` (`Id`)
            VALUES (7);INSERT INTO `NativeNodes` (`StorageId`,`GraphId`,`Id`,`TenantId`,`Enabled`)
            VALUES (11,7,21,0,1),(12,7,22,0,1);INSERT INTO `NativeEdges` (`StorageId`,`GraphId`,`FromId`,
            `ToId`,`TenantId`,`Enabled`) VALUES (31,7,21,22,0,1)
            """,
            cancellationToken);

        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var graph = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7L)
            .Structural();

        await graph.RebuildAsync(cancellationToken);
        using var observation = database.Probe.Observe();

        // Act
        var result = await graph
            .PathsBetween(21L, 22L)
            .ShortestAsync(cancellationToken);

        // Assert
        Assert.Equal(GraphPathOutcome.Found, result.Outcome);
        Assert.Equal(21L, result.Path!.Start.Key);
        Assert.Equal(22L, result.Path.End.Key);
        Assert.Single(result.Path);
        Assert.Contains(
            database.Probe.Commands,
            command => command.Sql.Contains(
                "NarrowRead_SimpleArc",
                StringComparison.Ordinal));

        Assert.DoesNotContain(
            database.Probe.Commands,
            command => command.Sql.Contains(
                "NarrowRead_CompactNode",
                StringComparison.Ordinal));

        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Empty(context.ChangeTracker.Entries());
    }
}
