namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphAdjacencyHostSaveTests
{
    /// <summary>Actual Host proof advancement and adjacency publication share the same admitted save.</summary>
    [Theory]
    [MemberData(nameof(Proofs))]
    public async Task SaveGraphHostChangesAsync_HostProofAndAdjacency_PublishOneActualSavedPrefix(
        string target,
        bool combined
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model =>
            {
                GraphHostSaveTestModel.Configure(model, combined);
                model.HasGraph<GraphHostSaveTestModel.Graph>(graph =>
                    graph.Adjacency(storage => storage.ToTables("ProofAdj_")));
            },
            accessRuleFilter: true,
            hostFilters: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext(tenant: 7);
        await GraphHostSaveTestModel.InitializeOwnerAsync(context, cancellationToken);
        await context.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO `NativeNodes` (`StorageId`,`GraphId`,`Id`,`TenantId`,`Enabled`)
            VALUES (101,7,11,7,1),(102,7,12,7,1)
            """,
            cancellationToken);

        await context.Database.ExecuteSqlRawAsync(
            """INSERT INTO `NativeAccessRules` (`Id`,`GraphId`,`NodeId`,`TenantId`) VALUES (1,7,11,7),(2,7,12,7)""",
            cancellationToken);

        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        await context
            .Graph<GraphHostSaveTestModel.Graph>()
            .InGraph(7L)
            .Structural()
            .RebuildAsync(cancellationToken);

        var owner = await context
            .Set<GraphHostSaveTestModel.Owner>()
            .SingleAsync(cancellationToken);

        await GraphHostSaveTestModel.AdvanceAsync(context, owner, cancellationToken);
        context.Add(
            new NativeEdge
            {
                GraphId = 7,
                FromId = 11,
                ToId = 12,
                TenantId = 7,
                Enabled = true,
            });

        // Act
        var saved = await context.SaveGraphHostChangesAsync(
            context.SaveChangesAsync,
            cancellationToken);

        var reaches = await context
            .Graph<GraphHostSaveTestModel.Graph>()
            .InGraph(7L)
            .Structural()
            .CanReachAsync(11L, 12L, cancellationToken);

        var arcs = await MaintenanceFixture.ScalarAsync(
            context,
            "SELECT COUNT(*) FROM `ProofAdj_SimpleArc`",
            cancellationToken);

        // Assert
        Assert.Equal(2, saved);
        Assert.True(reaches);
        Assert.Equal(1, arcs);
        Assert.Same(transaction, context.Database.CurrentTransaction);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>A dependency-only Host write cannot certify stale endpoint participation.</summary>
    [Theory]
    [MemberData(nameof(Proofs))]
    public async Task
        SaveGraphHostChangesAsync_DependencyWithdrawalWithSurvivingOriginals_RollsBackBeforeProofPublication(
            string target,
            bool combined
        )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model =>
            {
                GraphHostSaveTestModel.Configure(model, combined);
                model.HasGraph<GraphHostSaveTestModel.Graph>(graph =>
                    graph.Adjacency(storage => storage.ToTables("ProofAdj_")));
            },
            accessRuleFilter: true,
            hostFilters: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext(tenant: 7);
        await GraphHostSaveTestModel.InitializeOwnerAsync(context, cancellationToken);
        await context.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO `NativeNodes` (`StorageId`,`GraphId`,`Id`,`TenantId`,`Enabled`)
            VALUES (101,7,11,7,1),(102,7,12,7,1)
            """,
            cancellationToken);

        await context.Database.ExecuteSqlRawAsync(
            """INSERT INTO `NativeAccessRules` (`Id`,`GraphId`,`NodeId`,`TenantId`) VALUES (1,7,11,7),(2,7,12,7)""",
            cancellationToken);

        await context.Database.ExecuteSqlRawAsync(
            """INSERT INTO `NativeEdges` (`GraphId`,`FromId`,`ToId`,`TenantId`,`Enabled`) VALUES (7,11,12,7,1)""",
            cancellationToken);

        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        await context
            .Graph<GraphHostSaveTestModel.Graph>()
            .InGraph(7L)
            .Structural()
            .RebuildAsync(cancellationToken);

        var owner = await context
            .Set<GraphHostSaveTestModel.Owner>()
            .SingleAsync(cancellationToken);

        var rule = await context
            .Set<NativeAccessRule>()
            .SingleAsync(row => row.NodeId == 11, cancellationToken);

        context.Remove(rule);
        await GraphHostSaveTestModel.AdvanceAsync(context, owner, cancellationToken);

        var persisted = false;

        // Act
        var failure = await Record.ExceptionAsync(async () => await context.SaveGraphHostChangesAsync(
            async saveCancellationToken =>
            {
                var saved = await context.SaveChangesAsync(saveCancellationToken);
                persisted = true;

                return saved;
            },
            cancellationToken));

        var rules = await MaintenanceFixture.ScalarAsync(
            context,
            "SELECT COUNT(*) FROM `NativeAccessRules` WHERE `GraphId` = 7 AND `NodeId` = 11",
            cancellationToken);

        var arcs = await MaintenanceFixture.ScalarAsync(
            context,
            "SELECT COUNT(*) FROM `ProofAdj_SimpleArc`",
            cancellationToken);

        var originalStamp = await MaintenanceFixture.ScalarAsync(
            context,
            "SELECT COUNT(*) FROM `HostSaveOwners` WHERE `Revision` = 'state-1001'",
            cancellationToken);

        // Assert
        Assert.True(persisted, failure?.ToString());
        Assert.NotNull(failure);
        Assert.Equal(1, rules);
        Assert.Equal(1, arcs);
        Assert.Equal(1, originalStamp);
        Assert.Same(transaction, context.Database.CurrentTransaction);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Participation withdrawal refreshes every retained representation of the actual original.</summary>
    [Theory]
    [MemberData(nameof(Layouts))]
    public async Task SaveGraphHostChangesAsync_HostParticipationWithdrawal_PreservesIdentityWithoutDerivedArcs(
        string target,
        string layout,
        bool named
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database =
            await MaintenanceFixture.CreateAsync(_fixture, target, layout, named, cancellationToken);

        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        if (named)
        {
            await context
                .Graph<MaintenanceFixture.NamedGraph>()
                .InGraph(7L)
                .Structural()
                .RebuildAsync(cancellationToken);
        }
        else
        {
            await context
                .Graph<MaintenanceFixture.SimpleGraph>()
                .InGraph(7L)
                .Structural()
                .RebuildAsync(cancellationToken);
        }

        var id = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
        var original = await context
            .Set<MaintenanceFixture.Original>()
            .SingleAsync(
                row => row.StorageId == id,
                cancellationToken);

        original.Enabled = false;

        // Act
        var saved = await context.SaveGraphHostChangesAsync(
            context.SaveChangesAsync,
            cancellationToken);

        var table = named
            ? "Maint_MultiArc"
            : "Maint_SimpleArc";

        var arcs = await MaintenanceFixture.ScalarAsync(
            context,
            $$"""
            SELECT COUNT(*)
            FROM `{{table}}`
            """,
            cancellationToken);

        var rows = await context
            .Set<MaintenanceFixture.Original>()
            .CountAsync(row => row.StorageId == id, cancellationToken);

        // Assert
        Assert.Equal(1, saved);
        Assert.Equal(3, arcs);
        Assert.Equal(1, rows);
        Assert.Same(transaction, context.Database.CurrentTransaction);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>A node withdrawal with surviving incident originals is rejected instead of silently
    /// detaching.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task SaveGraphHostChangesAsync_HostNodeWithdrawal_RejectsAndRestoresItsIncidentDerivedRelation(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database =
            await MaintenanceFixture.CreateAsync(_fixture, target, "native", false, cancellationToken);

        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        await context
            .Graph<MaintenanceFixture.SimpleGraph>()
            .InGraph(7L)
            .Structural()
            .RebuildAsync(cancellationToken);

        var node = await context
            .Set<MaintenanceFixture.Node>()
            .SingleAsync(
                row => row.GraphId == 7
                    && row.Id == "first",
                cancellationToken);

        node.Enabled = false;

        var persisted = false;

        // Act
        var failure = await Record.ExceptionAsync(async () => await context.SaveGraphHostChangesAsync(
            async saveCancellationToken =>
            {
                var saved = await context.SaveChangesAsync(saveCancellationToken);
                persisted = true;

                return saved;
            },
            cancellationToken));

        var nodes = await MaintenanceFixture.ScalarAsync(
            context,
            "SELECT COUNT(*) FROM `MaintNodes` WHERE `GraphId` = 7 AND `Id` = 'first' AND `Enabled` = 1",
            cancellationToken);

        var arcs = await MaintenanceFixture.ScalarAsync(
            context,
            "SELECT COUNT(*) FROM `Maint_SimpleArc`",
            cancellationToken);

        // Assert
        Assert.True(persisted, failure?.ToString());
        Assert.NotNull(failure);
        Assert.Equal(1, nodes);
        Assert.Equal(4, arcs);
        Assert.Same(transaction, context.Database.CurrentTransaction);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Generated physical keys are captured for all actual entries before EF accepts them.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task SaveGraphHostChangesAsync_AdjacencyOnlyBatchedHostInsert_PublishesActualGeneratedOriginals(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var first = new NativeEdge
        {
            GraphId = 7,
            FromId = 1,
            ToId = 2,
            TenantId = 1,
            Enabled = true,
        };

        var second = new NativeEdge
        {
            GraphId = 7,
            FromId = 2,
            ToId = 3,
            TenantId = 1,
            Enabled = true,
        };

        context.AddRange(first, second);

        // Act
        var saved = await context.SaveGraphHostChangesAsync(
            context.SaveChangesAsync,
            cancellationToken);

        var reaches = await context
            .Graph<GraphLocalEdgeMutationTests.LocalGraph>()
            .InGraph(7L)
            .Structural()
            .CanReachAsync(1L, 3L, cancellationToken);

        var arcs = await MaintenanceFixture.ScalarAsync(
            context,
            "SELECT COUNT(*) FROM `HostAdj_SimpleArc`",
            cancellationToken);

        // Assert
        Assert.Equal(2, saved);
        Assert.True(first.StorageId > 0);
        Assert.True(second.StorageId > 0);
        Assert.NotEqual(first.StorageId, second.StorageId);
        Assert.True(reaches);
        Assert.Equal(2, arcs);
        Assert.Same(transaction, context.Database.CurrentTransaction);
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
