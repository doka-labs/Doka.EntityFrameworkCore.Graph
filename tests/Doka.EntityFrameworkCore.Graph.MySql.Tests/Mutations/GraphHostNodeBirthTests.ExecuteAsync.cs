namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphHostNodeBirthTests
{
    /// <summary>Allocates certified known-key births before maintaining their same-save incident originals.</summary>
    [Theory]
    [MemberData(nameof(GraphMutationRollbackTests.OriginalEffects), MemberType = typeof(GraphMutationRollbackTests))]
    public async Task ExecuteAsync_KnownNodeAndIncidentEdge_ShareOneHostSaveAndRollback(
        string target,
        bool fail
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigureKnown,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await host.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO `NativeGraphs` (`Id`)
            VALUES (7);INSERT INTO `NativeNodes` (`StorageId`,`GraphId`,`Id`,`TenantId`,`Enabled`)
            VALUES (101,7,1,0,1),(102,7,2,0,1),(103,7,3,0,1)
            """,
            cancellationToken);

        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var graph = host
            .Graph<KnownBirthGraph>()
            .InGraph(7L)
            .Structural();

        await graph.RebuildAsync(cancellationToken);
        await graph.RebuildAsync(cancellationToken);
        var original = new InvalidOperationException("Injected failure after actual same-save node and edge birth.");
        var node = new NativeNode
        {
            GraphId = 7L,
            Id = 4L,
            Enabled = true,
        };

        var edge = new NativeEdge
        {
            GraphId = 7L,
            FromId = 1L,
            ToId = 4L,
            Enabled = true,
        };

        List<GraphDirectEdgeChange<long, long, SimpleEdgeKey<long>>>? changes = null;
        var saved = 0;

        // Act
        var failure = await Record.ExceptionAsync(() => graph
            .Mutations()
            .WithDirectChanges()
            .ExecuteAsync(
                async (writer, callbackCancellationToken) => await writer
                    .Node(4L)
                    .AddUsingHostAsync(
                        async saveCancellationToken =>
                        {
                            // WHY: The awaited mutation or Host-save operation finishes its callback before this
                            // context is disposed.
                            // ReSharper disable once AccessToDisposedClosure
                            host.AddRange(node, edge);

                            // WHY: The awaited mutation or Host-save operation finishes its callback before this
                            // context is disposed.
                            // ReSharper disable once AccessToDisposedClosure
                            saved = await host.SaveGraphHostChangesAsync(

                                // WHY: The awaited Host save runs this save callback before the context is disposed.
                                // ReSharper disable once AccessToDisposedClosure
                                host.SaveChangesAsync,
                                saveCancellationToken);

                            if (fail)
                            {
                                throw original;
                            }
                        },
                        callbackCancellationToken),
                async (effects, callbackCancellationToken) =>
                    changes = await effects.DirectEdges!.ToListAsync(callbackCancellationToken),
                cancellationToken));

        var nodes = await host
            .Set<NativeNode>()
            .CountAsync(cancellationToken);

        var edges = await host
            .Set<NativeEdge>()
            .CountAsync(cancellationToken);

        var maps = await MaintenanceFixture.ScalarAsync(
            host,
            "SELECT COUNT(*) FROM `HostBirth_CompactNode` WHERE `N0`=4",
            cancellationToken);

        // Assert
        Assert.Equal(2, saved);
        Assert.True(node.StorageId > 0);
        Assert.True(edge.StorageId > 0);
        Assert.Equal(
            fail
                ? 3
                : 4,
            nodes);

        Assert.Equal(
            fail
                ? 0
                : 1,
            edges);

        Assert.Equal(
            fail
                ? 0
                : 2,
            maps);

        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(transaction, host.Database.CurrentTransaction);

        if (fail)
        {
            Assert.Same(original, failure);
            Assert.Null(changes);
            Assert.Equal(
                GraphRollbackDisposition.ScopeRolledBackHostUsable,
                GraphFailures.Inspect(original)!.Disposition);
        }
        else
        {
            Assert.Null(failure);
            Assert.NotNull(changes);
            var changed = Assert.Single(changes);
            Assert.Equal(GraphDirectEdgeChangeKind.Added, changed.Kind);
            Assert.Equal(1L, changed.Edge.Source);
            Assert.Equal(4L, changed.Edge.Target);
        }
    }

    /// <summary>Uses generated canonical output and dependent FK propagation before compact allocation.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ExecuteAsync_GeneratedCanonicalNodeAndDependentEdge_UseRealSavedOutputs(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigureGenerated,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await host.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO `NativeGraphs` (`Id`)
            VALUES (7);INSERT INTO `GeneratedHostNodes` (`Id`,`Slot`,`GraphId`,`Name`)
            VALUES (1,0,7,'one')
            """,
            cancellationToken);

        var source = await host
            .Set<GeneratedHostNode>()
            .SingleAsync(row => row.Id == 1L, cancellationToken);

        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var graph = host
            .Graph<GeneratedBirthGraph>()
            .InGraph(7L)
            .Structural();

        var definition = GraphModelMapping.Get(host.Model, typeof(GeneratedBirthGraph));
        Assert.Contains(definition.Adjacency!.Tables, table => table.Role is GraphAdjacencyTableRole.CompactNode);
        await graph.RebuildAsync(cancellationToken);
        var node = new GeneratedHostNode
        {
            GraphId = 7L,
            Name = "two",
        };

        var edge = new GeneratedHostEdge
        {
            GraphId = 7L,
            Source = source,
            Target = node,
        };

        List<GraphDirectEdgeChange<long, long, SimpleEdgeKey<long>>>? changes = null;
        var saved = 0;

        // Act
        var receipt = await graph
            .Mutations()
            .WithDirectChanges()
            .ExecuteAsync(
                async (_, callbackCancellationToken) =>
                {
                    host.AddRange(node, edge);
                    saved = await host.SaveGraphHostChangesAsync(
                        host.SaveChangesAsync,
                        callbackCancellationToken);
                },
                async (effects, callbackCancellationToken) =>
                    changes = await effects.DirectEdges!.ToListAsync(callbackCancellationToken),
                cancellationToken);

        var map = await host
            .Database
            .SqlQuery<long>(
                $"SELECT COUNT(*) AS `Value` FROM `GeneratedBirth_CompactNode` WHERE `N0`={node.Id}")
            .SingleAsync(cancellationToken);

        var reachable = await graph.CanReachAsync(1L, node.Id, cancellationToken);

        // Assert
        Assert.Equal(2, saved);
        Assert.True(node.StorageId > 0L);
        Assert.True(node.Id > 1L);
        Assert.True(edge.Id > 0L);
        Assert.Equal(node.Id, edge.ToId);
        Assert.Equal(1L, edge.FromId);
        Assert.Equal(1L, map);
        Assert.True(reachable);
        Assert.True(receipt.HasDirectChanges);
        Assert.Equal(1L, receipt.CompletedOperationCount);
        Assert.NotNull(changes);
        var changed = Assert.Single(changes);
        Assert.Equal(GraphDirectEdgeChangeKind.Added, changed.Kind);
        Assert.Equal(1L, changed.Edge.Source);
        Assert.Equal(node.Id, changed.Edge.Target);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }
}
