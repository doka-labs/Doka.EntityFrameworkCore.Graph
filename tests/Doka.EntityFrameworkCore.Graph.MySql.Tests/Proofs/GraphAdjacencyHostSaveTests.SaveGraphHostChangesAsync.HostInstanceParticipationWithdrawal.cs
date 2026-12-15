namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphAdjacencyHostSaveTests
{
    /// <summary>Withdrawing a live instance rejects the Host unit instead of leaving certified stale arcs.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task SaveGraphHostChangesAsync_HostInstanceParticipationWithdrawal_RestoresTheWholeLiveScope(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model =>
            {
                Configure(model);
                model
                    .Entity<NativeGraphInstance>()
                    .Property<bool>("Eligible")
                    .HasDefaultValue(true);

                model
                    .Entity<NativeGraphInstance>()
                    .HasQueryFilter(row => EF.Property<bool>(row, "Eligible"));
            },
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await GraphLocalEdgeMutationTests.SeedAsync(context, cancellationToken);
        await GraphLocalEdgeMutationTests.SeedOriginalAsync(context, cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        await context
            .Graph<GraphLocalEdgeMutationTests.LocalGraph>()
            .InGraph(7L)
            .Structural()
            .RebuildAsync(cancellationToken);

        var instance = await context
            .Set<NativeGraphInstance>()
            .SingleAsync(cancellationToken);

        context
            .Entry(instance)
            .Property<bool>("Eligible")
            .CurrentValue = false;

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

        var active = await MaintenanceFixture.ScalarAsync(
            context,
            "SELECT COUNT(*) FROM `NativeGraphs` WHERE `Eligible` = 1",
            cancellationToken);

        var arcs = await MaintenanceFixture.ScalarAsync(
            context,
            "SELECT COUNT(*) FROM `HostAdj_SimpleArc`",
            cancellationToken);

        // Assert
        Assert.True(persisted, failure?.ToString());

        // WHY: The diagnostic argument must also handle null when the preceding type predicate is false.
        // ReSharper disable once ConditionalAccessQualifierIsNonNullableAccordingToAPIContract
        Assert.True(failure is GraphReferenceException, failure?.ToString());
        Assert.Equal(GraphRollbackDisposition.ScopeRolledBackHostUsable, GraphFailures.Inspect(failure!)!.Disposition);
        Assert.Equal(1, active);
        Assert.Equal(1, arcs);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }

    /// <summary>A genuinely new instance persists without claiming coverage until explicit public rebuild.</summary>
    [Theory]
    [MemberData(nameof(InstanceKeys))]
    public async Task SaveGraphHostChangesAsync_NewHostInstance_RequiresExplicitRebuildBeforeAdjacencyCoverage(
        string target,
        bool generated
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model =>
            {
                Configure(model);

                if (generated)
                {
                    model
                        .Entity<NativeGraphInstance>()
                        .Property(row => row.Id)
                        .ValueGeneratedOnAdd();
                }
            },
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var instance = new NativeGraphInstance
        {
            Id = generated
                ? 0
                : 31,
        };

        context.Add(instance);

        // Act
        var saved = await context.SaveGraphHostChangesAsync(context.SaveChangesAsync, cancellationToken);

        var before = await MaintenanceFixture.ScalarAsync(
            context,
            "SELECT COUNT(*) FROM `HostAdj_Scope`",
            cancellationToken);

        await context
            .Graph<GraphLocalEdgeMutationTests.LocalGraph>()
            .InGraph(instance.Id)
            .Structural()
            .RebuildAsync(cancellationToken);

        var after = await MaintenanceFixture.ScalarAsync(
            context,
            "SELECT COUNT(*) FROM `HostAdj_Scope` WHERE `ActiveGeneration` IS NOT NULL AND `ActiveProof` = 1",
            cancellationToken);

        var arcs = await MaintenanceFixture.ScalarAsync(
            context,
            "SELECT COUNT(*) FROM `HostAdj_SimpleArc`",
            cancellationToken);

        // Assert
        Assert.Equal(1, saved);
        Assert.True(instance.Id > 0);
        Assert.Equal(0, before);
        Assert.Equal(1, after);
        Assert.Equal(0, arcs);
        Assert.Same(transaction, context.Database.CurrentTransaction);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>A participating node data update reconciles genuine incident originals through the real EF
    /// step.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task SaveGraphHostChangesAsync_HostNode_UpdatePreservesAllActualIncidentOriginalContributions(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MaintenanceFixture.CreateAsync(
            _fixture,
            target,
            "native",
            false,
            cancellationToken);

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
            .SingleAsync(row => row.GraphId == 7 && row.Id == "first", cancellationToken);

        node.Payload = "updated";

        // Act
        var saved = await context.SaveGraphHostChangesAsync(context.SaveChangesAsync, cancellationToken);

        var arcs = await MaintenanceFixture.ScalarAsync(
            context,
            "SELECT COUNT(*) FROM `Maint_SimpleArc`",
            cancellationToken);

        var current = await MaintenanceFixture.ScalarAsync(
            context,
            "SELECT COUNT(*) FROM `MaintNodes` WHERE `Id` = 'first' AND `Payload` = 'updated'",
            cancellationToken);

        var reaches = await context
            .Graph<MaintenanceFixture.SimpleGraph>()
            .InGraph(7L)
            .Structural()
            .CanReachAsync("first", "second", cancellationToken);

        // Assert
        Assert.Equal(1, saved);
        Assert.Equal(4, arcs);
        Assert.Equal(1, current);
        Assert.True(reaches);
        Assert.Same(transaction, context.Database.CurrentTransaction);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Initial children require the explicitly initialized scope before the Host delegate can run.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task SaveGraphHostChangesAsync_NewHostInstanceChildren_RequireTheExplicitInitializationBoundary(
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

        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        context.Add(new NativeGraphInstance { Id = 31 });
        context.Add(
            new NativeNode
            {
                GraphId = 31,
                Id = 1,
                Enabled = true,
            });

        var called = false;

        // Act
        var failure = await Record.ExceptionAsync(async () => await context.SaveGraphHostChangesAsync(
            saveCancellationToken =>
            {
                called = true;

                return context.SaveChangesAsync(saveCancellationToken);
            },
            cancellationToken));

        var owners = await MaintenanceFixture.ScalarAsync(
            context,
            "SELECT COUNT(*) FROM `NativeGraphs`",
            cancellationToken);

        var headers = await MaintenanceFixture.ScalarAsync(
            context,
            "SELECT COUNT(*) FROM `HostAdj_Scope`",
            cancellationToken);

        // Assert
        Assert.IsType<GraphMutationRejectedException>(failure);
        Assert.False(called);
        Assert.Equal(0, owners);
        Assert.Equal(0, headers);
        Assert.Same(transaction, context.Database.CurrentTransaction);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>A failed new-instance save restores the Host prefix without publishing initialization.</summary>
    [Theory]
    [MemberData(nameof(InstanceKeys))]
    public async Task SaveGraphHostChangesAsync_NewHostInstanceFailure_PreservesExceptionIdentityAndRestoresThePrefix(
        string target,
        bool generated
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model =>
            {
                Configure(model);

                if (generated)
                {
                    model
                        .Entity<NativeGraphInstance>()
                        .Property(row => row.Id)
                        .ValueGeneratedOnAdd();
                }
            },
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        context.Add(
            new NativeGraphInstance
            {
                Id = generated
                    ? 0
                    : 31,
            });

        var injected = new InvalidOperationException("after actual new-instance persistence");

        // Act
        var failure = await Record.ExceptionAsync(async () => await context.SaveGraphHostChangesAsync(
            async saveCancellationToken =>
            {
                await context.SaveChangesAsync(saveCancellationToken);

                throw injected;
            },
            cancellationToken));

        var owners = await MaintenanceFixture.ScalarAsync(
            context,
            "SELECT COUNT(*) FROM `NativeGraphs`",
            cancellationToken);

        var headers = await MaintenanceFixture.ScalarAsync(
            context,
            "SELECT COUNT(*) FROM `HostAdj_Scope`",
            cancellationToken);

        // Assert
        Assert.Same(injected, failure);
        Assert.Equal(GraphRollbackDisposition.ScopeRolledBackHostUsable, GraphFailures.Inspect(failure!)!.Disposition);
        Assert.Equal(0, owners);
        Assert.Equal(0, headers);
        Assert.Same(transaction, context.Database.CurrentTransaction);
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
