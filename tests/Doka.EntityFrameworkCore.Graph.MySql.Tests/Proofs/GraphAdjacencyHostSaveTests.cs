namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Exercises actual admitted EF saves and maintained adjacency in the same Host transaction.</summary>
public sealed class GraphAdjacencyHostSaveTests
{
    private readonly GraphDatabaseFixture _fixture;

    public GraphAdjacencyHostSaveTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Gets the existing selected native targets.</summary>
    public static TheoryData<string> Targets => GraphDirectReadTests.SelectedTargets;

    /// <summary>Gets the existing native and compact adjacency layouts.</summary>
    public static TheoryData<string, string, bool> Layouts => MaintenanceFixture.Layouts();

    /// <summary>Gets separate and shared Host proof stamps.</summary>
    public static TheoryData<string, bool> Proofs => GraphHostProofSaveTests.Compositions;

    /// <summary>Gets tight finite capacities around genuine native envelope acquisition.</summary>
    public static TheoryData<string, int> EnvelopeBudgets
    {
        get
        {
            var cases = new TheoryData<string, int>();

            foreach (var target in MariaDbTarget.Selected())
            {
                cases.Add(target.Alias, 0);
                cases.Add(target.Alias, 2);
                cases.Add(target.Alias, 3);
                cases.Add(target.Alias, 4);
                cases.Add(target.Alias, 5);
                cases.Add(target.Alias, 6);
            }

            return cases;
        }
    }

    /// <summary>Gets caller-assigned and native-generated instance identities.</summary>
    public static TheoryData<string, bool> InstanceKeys => GraphHostProofSaveTests.Compositions;

    /// <summary>Actual Host proof advancement and adjacency publication share the same admitted save.</summary>
    [Theory]
    [MemberData(nameof(Proofs))]
    public async Task HostProofAndAdjacencyPublishOneActualSavedPrefix(
        string target,
        bool combined
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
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
            cancellationToken: token);

        await using var context = database.CreateContext(tenant: 7);
        await GraphHostSaveTestModel.InitializeOwnerAsync(context, token);
        await context.Database.ExecuteSqlRawAsync(
            "INSERT INTO `NativeNodes` "
            + "(`StorageId`,`GraphId`,`Id`,`TenantId`,`Enabled`) VALUES (101,7,11,7,1),(102,7,12,7,1)",
            token);

        await context.Database.ExecuteSqlRawAsync(
            "INSERT INTO `NativeAccessRules` "
            + "(`Id`,`GraphId`,`NodeId`,`TenantId`) VALUES (1,7,11,7),(2,7,12,7)",
            token);

        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            token);

        await context
            .Graph<GraphHostSaveTestModel.Graph>()
            .InGraph(7L)
            .Structural()
            .RebuildAsync(token);

        var owner = await context
            .Set<GraphHostSaveTestModel.Owner>()
            .SingleAsync(token);

        await GraphHostSaveTestModel.AdvanceAsync(context, owner, token);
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
        var saved = await context.SaveGraphHostChangesAsync(save => context.SaveChangesAsync(save), token);
        var reaches = await context
            .Graph<GraphHostSaveTestModel.Graph>()
            .InGraph(7L)
            .Structural()
            .CanReachAsync(11L, 12L, token);

        var arcs = await MaintenanceFixture.ScalarAsync(context, "SELECT COUNT(*) FROM `ProofAdj_SimpleArc`", token);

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
    public async Task DependencyWithdrawalWithSurvivingOriginalsRollsBackBeforeProofPublication(
        string target,
        bool combined
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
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
            cancellationToken: token);

        await using var context = database.CreateContext(tenant: 7);
        await GraphHostSaveTestModel.InitializeOwnerAsync(context, token);
        await context.Database.ExecuteSqlRawAsync(
            "INSERT INTO `NativeNodes` "
            + "(`StorageId`,`GraphId`,`Id`,`TenantId`,`Enabled`) VALUES (101,7,11,7,1),(102,7,12,7,1)",
            token);

        await context.Database.ExecuteSqlRawAsync(
            "INSERT INTO `NativeAccessRules` "
            + "(`Id`,`GraphId`,`NodeId`,`TenantId`) VALUES (1,7,11,7),(2,7,12,7)",
            token);

        await context.Database.ExecuteSqlRawAsync(
            "INSERT INTO `NativeEdges` "
            + "(`GraphId`,`FromId`,`ToId`,`TenantId`,`Enabled`) VALUES (7,11,12,7,1)",
            token);

        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            token);

        await context
            .Graph<GraphHostSaveTestModel.Graph>()
            .InGraph(7L)
            .Structural()
            .RebuildAsync(token);

        var owner = await context
            .Set<GraphHostSaveTestModel.Owner>()
            .SingleAsync(token);

        var rule = await context
            .Set<NativeAccessRule>()
            .SingleAsync(row => row.NodeId == 11, token);

        context.Remove(rule);
        await GraphHostSaveTestModel.AdvanceAsync(context, owner, token);

        var persisted = false;

        // Act
        var failure = await Record.ExceptionAsync(async () => await context.SaveGraphHostChangesAsync(
            async save =>
            {
                var saved = await context.SaveChangesAsync(save);
                persisted = true;

                return saved;
            },
            token));

        var rules = await MaintenanceFixture.ScalarAsync(
            context,
            "SELECT COUNT(*) FROM `NativeAccessRules` WHERE `GraphId` = 7 AND `NodeId` = 11",
            token);

        var arcs = await MaintenanceFixture.ScalarAsync(context, "SELECT COUNT(*) FROM `ProofAdj_SimpleArc`", token);
        var originalStamp = await MaintenanceFixture.ScalarAsync(
            context,
            "SELECT COUNT(*) FROM `HostSaveOwners` WHERE `Revision` = 'state-1001'",
            token);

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
    public async Task HostParticipationWithdrawalPreservesIdentityWithoutDerivedArcs(
        string target,
        string layout,
        bool named
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var database = await MaintenanceFixture.CreateAsync(_fixture, target, layout, named, token);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            token);

        if (named)
        {
            await context
                .Graph<MaintenanceFixture.NamedGraph>()
                .InGraph(7L)
                .Structural()
                .RebuildAsync(token);
        }
        else
        {
            await context
                .Graph<MaintenanceFixture.SimpleGraph>()
                .InGraph(7L)
                .Structural()
                .RebuildAsync(token);
        }

        var id = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
        var original = await context
            .Set<MaintenanceFixture.Original>()
            .SingleAsync(
                row => row.StorageId == id,
                token);

        original.Enabled = false;

        // Act
        var saved = await context.SaveGraphHostChangesAsync(save => context.SaveChangesAsync(save), token);
        var table = named
            ? "Maint_MultiArc"
            : "Maint_SimpleArc";

        var arcs = await MaintenanceFixture.ScalarAsync(context, "SELECT COUNT(*) FROM `" + table + "`", token);
        var rows = await context
            .Set<MaintenanceFixture.Original>()
            .CountAsync(row => row.StorageId == id, token);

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
    public async Task HostNodeWithdrawalRejectsAndRestoresItsIncidentDerivedRelation(
        string target
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var database = await MaintenanceFixture.CreateAsync(_fixture, target, "native", false, token);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            token);

        await context
            .Graph<MaintenanceFixture.SimpleGraph>()
            .InGraph(7L)
            .Structural()
            .RebuildAsync(token);

        var node = await context
            .Set<MaintenanceFixture.Node>()
            .SingleAsync(
                row => row.GraphId == 7
                    && row.Id == "first",
                token);

        node.Enabled = false;

        var persisted = false;

        // Act
        var failure = await Record.ExceptionAsync(async () => await context.SaveGraphHostChangesAsync(
            async save =>
            {
                var saved = await context.SaveChangesAsync(save);
                persisted = true;

                return saved;
            },
            token));

        var nodes = await MaintenanceFixture.ScalarAsync(
            context,
            "SELECT COUNT(*) FROM `MaintNodes` WHERE `GraphId` = 7 AND `Id` = 'first' AND `Enabled` = 1",
            token);

        var arcs = await MaintenanceFixture.ScalarAsync(context, "SELECT COUNT(*) FROM `Maint_SimpleArc`", token);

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
    public async Task AdjacencyOnlyBatchedHostInsertPublishesActualGeneratedOriginals(
        string target
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, token);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            token);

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
        var saved = await context.SaveGraphHostChangesAsync(save => context.SaveChangesAsync(save), token);
        var reaches = await context
            .Graph<GraphLocalEdgeMutationTests.LocalGraph>()
            .InGraph(7L)
            .Structural()
            .CanReachAsync(1L, 3L, token);

        var arcs = await MaintenanceFixture.ScalarAsync(context, "SELECT COUNT(*) FROM `HostAdj_SimpleArc`", token);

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

    /// <summary>Changing an endpoint replaces the exact old contribution before publishing the new one.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task HostEndpointUpdateReplacesTheDerivedOriginalAtomically(
        string target
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, token, original: true);
        await using var context = database.CreateContext();
        var edge = await context
            .Set<NativeEdge>()
            .SingleAsync(token);

        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            token);

        edge.ToId = 3;

        // Act
        var saved = await context.SaveGraphHostChangesAsync(save => context.SaveChangesAsync(save), token);
        var graph = context
            .Graph<GraphLocalEdgeMutationTests.LocalGraph>()
            .InGraph(7L)
            .Structural();

        var old = await graph.CanReachAsync(1L, 2L, token);
        var current = await graph.CanReachAsync(1L, 3L, token);
        var arcs = await MaintenanceFixture.ScalarAsync(context, "SELECT COUNT(*) FROM `HostAdj_SimpleArc`", token);

        // Assert
        Assert.Equal(1, saved);
        Assert.False(old);
        Assert.True(current);
        Assert.Equal(1, arcs);
        Assert.Same(transaction, context.Database.CurrentTransaction);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Removing an actual original does not leave stale derived ownership or orientations.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task HostDeleteRemovesTheActualDerivedContribution(
        string target
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, token, original: true);
        await using var context = database.CreateContext();
        var edge = await context
            .Set<NativeEdge>()
            .SingleAsync(token);

        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            token);

        context.Remove(edge);

        // Act
        var saved = await context.SaveGraphHostChangesAsync(save => context.SaveChangesAsync(save), token);
        var arcs = await MaintenanceFixture.ScalarAsync(context, "SELECT COUNT(*) FROM `HostAdj_SimpleArc`", token);
        var originals = await context
            .Set<NativeEdge>()
            .CountAsync(token);

        // Assert
        Assert.Equal(1, saved);
        Assert.Equal(0, arcs);
        Assert.Equal(0, originals);
        Assert.Same(transaction, context.Database.CurrentTransaction);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>A native duplicate cannot leave one of the batch's originals or arcs committed.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task AConflictingHostBatchRestoresTheWholeOriginalAndDerivedPrefix(
        string target
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, token);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            token);

        context.AddRange(
            new NativeEdge
            {
                GraphId = 7,
                FromId = 1,
                ToId = 2,
                TenantId = 1,
                Enabled = true,
            },
            new NativeEdge
            {
                GraphId = 7,
                FromId = 1,
                ToId = 2,
                TenantId = 1,
                Enabled = true,
            });

        // Act
        var failure = await Record.ExceptionAsync(async () => await context.SaveGraphHostChangesAsync(
            save => context.SaveChangesAsync(save),
            token));

        var originals = await MaintenanceFixture.ScalarAsync(context, "SELECT COUNT(*) FROM `NativeEdges`", token);
        var arcs = await MaintenanceFixture.ScalarAsync(context, "SELECT COUNT(*) FROM `HostAdj_SimpleArc`", token);

        // Assert
        Assert.NotNull(failure);
        Assert.Equal(0, originals);
        Assert.Equal(0, arcs);
        Assert.Equal(GraphRollbackDisposition.ScopeRolledBackHostUsable, GraphFailures.Inspect(failure)!.Disposition);
        Assert.Same(transaction, context.Database.CurrentTransaction);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>A Host delegate's failure keeps its identity while the coordinated saved prefix rolls back.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task AHostFailureAfterEFExecutionPreservesIdentityAndRollsBackBothRelations(
        string target
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, token);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            token);

        context.Add(
            new NativeEdge
            {
                GraphId = 7,
                FromId = 1,
                ToId = 2,
                TenantId = 1,
                Enabled = true,
            });

        var injected = new InvalidOperationException("after actual EF save");

        // Act
        var failure = await Record.ExceptionAsync(async () => await context.SaveGraphHostChangesAsync(
            async save =>
            {
                await context.SaveChangesAsync(save);

                throw injected;
            },
            token));

        var originals = await MaintenanceFixture.ScalarAsync(context, "SELECT COUNT(*) FROM `NativeEdges`", token);
        var arcs = await MaintenanceFixture.ScalarAsync(context, "SELECT COUNT(*) FROM `HostAdj_SimpleArc`", token);

        // Assert
        Assert.Same(injected, failure);
        Assert.Equal(0, originals);
        Assert.Equal(0, arcs);
        Assert.Equal(GraphRollbackDisposition.ScopeRolledBackHostUsable, GraphFailures.Inspect(failure!)!.Disposition);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>A concurrent Host update respects a local removal under compatible shared header locks.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task HostUpdateAndLocalRemoveWaitOnTheOriginalWithoutLosingAtomicity(
        string target
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, token, original: true);
        await using var host = database.CreateContext();
        await using var writer = database.CreateContext();
        var options = new DbContextOptionsBuilder<WriterReadBasisContext>();
        database.ConfigureOptions(
            options,
            pooling: false,
            reset: true,
            configureServices: static services =>
                services.Replace(
                    ServiceDescriptor.Singleton<
                        IModelCacheKeyFactory, WriterReadBasisModelCacheKeyFactory>()));

        await using var audit = new WriterReadBasisContext(options.Options, WriterReadFilterProfile.Flat)
        {
            NativeLockObservationGate = database.NativeLockObservationGate,
        };

        database.TrackContext(audit);
        await WriterReadBasisFixture.OpenOwnedSessionAsync(audit, WriterSnapshotProfile.Default, token);
        await host.Database.OpenConnectionAsync(token);
        await writer.Database.OpenConnectionAsync(token);
        var strictSnapshot = await MySqlTestSessionFacts.ReadSnapshotProfileAsync(host, token);
        await using var hostTransaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            token);

        await using var writerTransaction = await writer.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            token);

        var original = await host
            .Set<NativeEdge>()
            .SingleAsync(token);

        original.ToId = 3;
        var holder = ((MySqlConnection)writer.Database.GetDbConnection()).ServerThread;
        var waiter = ((MySqlConnection)host.Database.GetDbConnection()).ServerThread;
        using var watchdog = TestExecutionPolicy.CreateWatchdog(token);
        Task<int>? pending = null;
        WriterLockWaitObservation? blocked = null;
        Exception? failure = null;

        // Act
        try
        {
            await writer
                .Graph<GraphLocalEdgeMutationTests.LocalGraph>()
                .InGraph(7L)
                .Mutations()
                .Edge(1L, 2L)
                .RemoveAsync(token);

            pending = host.SaveGraphHostChangesAsync(save => host.SaveChangesAsync(save), watchdog.Token);
            blocked = await WriterReadBasisFixture.WaitForLockAsync(audit, pending, waiter, holder, watchdog.Token);
            await writerTransaction.CommitAsync(token);
            failure = await Record.ExceptionAsync(async () => await pending);
        }
        finally
        {
            if (pending is not null
                && !pending.IsCompleted)
            {
                await writerTransaction.RollbackAsync(CancellationToken.None);
                _ = await Record.ExceptionAsync(async () => await pending);
            }
        }

        await using var oracle = database.CreateContext();
        await oracle.Database.OpenConnectionAsync(token);
        var originals = await MaintenanceFixture.ScalarAsync(oracle, "SELECT COUNT(*) FROM `NativeEdges`", token);
        var arcs = await MaintenanceFixture.ScalarAsync(oracle, "SELECT COUNT(*) FROM `HostAdj_SimpleArc`", token);

        var hostActive = await MySqlTestSessionFacts.ReadTransactionActiveAsync(host, token);
        TestContext.Current.TestOutputHelper?.WriteLine(
            "Native conflict profile: target={0}, strictSnapshot={1}, hostActive={2}",
            target,
            strictSnapshot?.ToString() ?? "unavailable",
            hostActive);

        // Assert
        Assert.Contains(
            "NativeEdges",
            Assert.IsType<WriterLockWaitObservation>(blocked)
                .Requested.Table,
            StringComparison.Ordinal);

        if (strictSnapshot is true)
        {
            Assert.Equal(
                1020,
                Assert.IsType<MySqlException>(failure)
                    .Number);

            Assert.Equal(GraphRollbackDisposition.HostAlreadyRolledBack, GraphFailures.Inspect(failure!)!.Disposition);
            Assert.False(hostActive);
        }
        else
        {
            // WHY: Strict snapshot defaults differ between MariaDB versions and is absent on MySQL.
            // Without it, the current locking read sees the deletion and EF rejects the zero-row UPDATE.
            Assert.IsType<DbUpdateConcurrencyException>(failure);
            Assert.Equal(
                GraphRollbackDisposition.ScopeRolledBackHostUsable,
                GraphFailures.Inspect(failure!)!.Disposition);

            Assert.True(hostActive);
        }

        Assert.Equal(0, originals);
        Assert.Equal(0, arcs);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(hostTransaction, host.Database.CurrentTransaction);
    }

    /// <summary>Tight finite capacities preserve balanced ownership through failure and successful
    /// acquisition.</summary>
    [Theory]
    [MemberData(nameof(EnvelopeBudgets))]
    public async Task HostEnvelopeBudgetBoundariesBalancePartiallyAcquiredNativeOwners(
        string target,
        int capacity
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, token);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            token);

        context.Add(
            new NativeEdge
            {
                GraphId = 7,
                FromId = 1,
                ToId = 2,
                TenantId = 1,
                Enabled = true,
            });

        var execution = new GraphExecutionScope(new GraphQueryOptions { MaxRetainedSearchStates = 4096 }, token);
        using var plan = GraphHostMutationPlan.Create(context, execution);
        plan.CaptureEntries();
        var binding = GraphBinding.Create(context, typeof(GraphLocalEdgeMutationTests.LocalGraph));
        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(binding, execution, boundary, token);
        frame.BindHostDefinitions([binding]);
        var baseline = execution.RetainedRecords!.Value;
        var filler = 4096L - baseline - capacity;
        execution.Retain(filler);
        Exception? failure;

        // Act
        using (var transition = new MySqlGraphAdjacencyHostSave(frame, plan, _ => binding))
        {
            failure = await Record.ExceptionAsync(async () => await transition.PrepareEnvelopesAsync(null, token));
        }

        var after = execution.RetainedRecords;
        execution.Release(filler);
        if (failure is null)
        {
            await frame.CompleteAsync(token);
        }
        else
        {
            await frame.CompensateAsync(failure, token);
        }

        plan.Dispose();

        // Assert
        if (capacity < 6)
        {
            Assert.IsType<GraphBudgetExceededException>(failure);
        }
        else
        {
            Assert.Null(failure);
        }

        Assert.Equal(baseline + filler, after);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(transaction, context.Database.CurrentTransaction);
        Assert.Empty(boundary.CleanupFailures);
    }

    /// <summary>EF's immutable scoped witness key rejects an attempted Host scope move before any graph
    /// effect.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task HostOriginalScopeMovePreservesEFImmutableKeyContractAndBothScopes(
        string target
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, token, original: true);
        await using var context = database.CreateContext();
        await context.Database.ExecuteSqlRawAsync(
            "INSERT INTO `NativeGraphs` (`Id`) VALUES (8);"
            + "INSERT INTO `NativeNodes` (`GraphId`,`Id`,`TenantId`,`Enabled`) VALUES (8,1,0,1),(8,2,0,1)",
            token);

        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            token);

        await context
            .Graph<GraphLocalEdgeMutationTests.LocalGraph>()
            .InGraph(8L)
            .Structural()
            .RebuildAsync(token);

        var original = await context
            .Set<NativeEdge>()
            .SingleAsync(token);

        original.GraphId = 8;

        // Act
        var failure = await Record.ExceptionAsync(async () => await context.SaveGraphHostChangesAsync(
            save => context.SaveChangesAsync(save),
            token));

        var previous = await context
            .Graph<GraphLocalEdgeMutationTests.LocalGraph>()
            .InGraph(7L)
            .Structural()
            .CanReachAsync(1L, 2L, token);

        var current = await context
            .Graph<GraphLocalEdgeMutationTests.LocalGraph>()
            .InGraph(8L)
            .Structural()
            .CanReachAsync(1L, 2L, token);

        var arcs = await MaintenanceFixture.ScalarAsync(context, "SELECT COUNT(*) FROM `HostAdj_SimpleArc`", token);

        // Assert
        Assert.IsType<InvalidOperationException>(failure);
        Assert.Contains("part of a key", failure.Message, StringComparison.Ordinal);
        Assert.True(previous);
        Assert.False(current);
        Assert.Equal(1, arcs);
        Assert.Equal(
            7,
            (await context
                .Set<NativeEdge>()
                .AsNoTracking()
                .SingleAsync(token)).GraphId);

        Assert.Same(transaction, context.Database.CurrentTransaction);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Preserves genuine EF preparation failure and releases the coordinator for a later save.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task HostKeyPreparationFailurePreservesPrimaryCleanupAndCoordinatorReuse(
        string target
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, token, original: true);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            token);

        var original = await context
            .Set<NativeEdge>()
            .SingleAsync(token);

        original.GraphId = 8;
        var execution = new GraphExecutionScope(new GraphQueryOptions { MaxRetainedSearchStates = 4096 }, token);
        var coordinator = context.GetService<GraphHostSaveCoordinator>();
        var commands = database.Probe.Commands.Count;
        var calls = 0;

        // Act
        var failure = await Record.ExceptionAsync(() => coordinator.ExecuteAsync(
            context,
            execution,
            save =>
            {
                calls++;

                return context.SaveChangesAsync(save);
            },
            token));

        var afterFailure = database.Probe.Commands.Count;
        original.GraphId = 7;
        context.ChangeTracker.DetectChanges();
        var recovered = await context.SaveGraphHostChangesAsync(save => context.SaveChangesAsync(save), token);
        var stored = await context
            .Set<NativeEdge>()
            .AsNoTracking()
            .SingleAsync(token);

        // Assert
        Assert.IsType<InvalidOperationException>(failure);
        Assert.Contains("part of a key", failure.Message, StringComparison.Ordinal);
        Assert.Equal(0, calls);
        Assert.Equal(commands, afterFailure);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, recovered);
        Assert.Equal(7, stored.GraphId);
        Assert.Same(transaction, context.Database.CurrentTransaction);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>A caught EF preparation failure poisons the group and restores its earlier graph child.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task CaughtHostKeyPreparationFailurePreservesPrimaryAndRestoresGroup(
        string target
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, token, original: true);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            token);

        var original = await context
            .Set<NativeEdge>()
            .SingleAsync(token);

        var writer = context
            .Graph<GraphLocalEdgeMutationTests.LocalGraph>()
            .InGraph(7L)
            .Mutations();

        Exception? captured = null;
        var calls = 0;

        // Act
        var failure = await Record.ExceptionAsync(() => writer.ExecuteAsync(
            async (children, cancellation) =>
            {
                await children.AddEdgeAsync(1L, 3L, cancellation);
                original.GraphId = 8;
                captured = await Record.ExceptionAsync(() => context.SaveGraphHostChangesAsync(
                    save =>
                    {
                        calls++;

                        return context.SaveChangesAsync(save);
                    },
                    cancellation));
            },
            token));

        var stored = await context
            .Set<NativeEdge>()
            .AsNoTracking()
            .ToListAsync(token);

        // Assert
        var primary = Assert.IsType<InvalidOperationException>(failure);
        Assert.Contains("part of a key", primary.Message, StringComparison.Ordinal);
        Assert.Same(captured, primary);
        Assert.Equal(0, calls);
        Assert.Equal(
            7,
            Assert.Single(stored)
                .GraphId);

        Assert.Equal(
            GraphRollbackDisposition.ScopeRolledBackHostUsable,
            GraphFailures.Inspect(primary)!.Disposition);

        Assert.Same(transaction, context.Database.CurrentTransaction);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>One actual saved original contributes to every retained compatible generation.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task HostInsertUpdatesEveryGenuineRetainedCompatibleGeneration(
        string target
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, token);
        await using var context = database.CreateContext();
        var descriptor = GraphBinding.Create(context, typeof(GraphLocalEdgeMutationTests.LocalGraph))
            .Descriptor;

        var generation = descriptor.Adjacency!.Tables.Single(table => table.Role is GraphAdjacencyTableRole.Generation);
        var entity = context.Model.FindEntityType(generation.EntityName)!;
        var table = StoreObjectIdentifier.Table(entity.GetTableName()!, entity.GetSchema());
        var sql = context.GetService<ISqlGenerationHelper>();
        var columns = entity
            .GetProperties()
            .ToArray();

        var targetColumns = string.Join(
            ",",
            columns.Select(property =>
                sql.DelimitIdentifier(property.GetColumnName(table)!)));

        var sourceColumns = string.Join(
            ",",
            columns.Select(property => property.Name is "Generation"
                ? "2"
                : sql.DelimitIdentifier(property.GetColumnName(table)!)));

        // WHY: The clone is an actually empty covered generation. Every varying identifier
        // comes from the finalized model and is quoted by EF's native SQL identifier helper.
        var cloneSql = "INSERT INTO `HostAdj_Generation` ("
            + targetColumns
            + ") SELECT "
            + sourceColumns
            + " FROM `HostAdj_Generation` WHERE `Generation` = 1;"
            + "UPDATE `HostAdj_Scope` SET `NextGeneration` = 3";

        await context.Database.ExecuteSqlRawAsync(cloneSql, token);
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            token);

        context.Add(
            new NativeEdge
            {
                GraphId = 7,
                FromId = 1,
                ToId = 2,
                TenantId = 1,
                Enabled = true,
            });

        // Act
        await context.SaveGraphHostChangesAsync(save => context.SaveChangesAsync(save), token);
        var arcs = await MaintenanceFixture.ScalarAsync(context, "SELECT COUNT(*) FROM `HostAdj_SimpleArc`", token);
        var represented = await MaintenanceFixture.ScalarAsync(
            context,
            "SELECT COUNT(DISTINCT `Generation`) FROM `HostAdj_SimpleArc`",
            token);

        var reaches = await context
            .Graph<GraphLocalEdgeMutationTests.LocalGraph>()
            .InGraph(7L)
            .Structural()
            .CanReachAsync(1L, 2L, token);

        // Assert
        Assert.Equal(2, arcs);
        Assert.Equal(2, represented);
        Assert.True(reaches);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }

    /// <summary>Withdrawing a live instance rejects the Host unit instead of leaving certified stale arcs.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task HostInstanceParticipationWithdrawalRestoresTheWholeLiveScope(
        string target
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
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
            cancellationToken: token);

        await using var context = database.CreateContext();
        await GraphLocalEdgeMutationTests.SeedAsync(context, token);
        await GraphLocalEdgeMutationTests.SeedOriginalAsync(context, token);
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            token);

        await context
            .Graph<GraphLocalEdgeMutationTests.LocalGraph>()
            .InGraph(7L)
            .Structural()
            .RebuildAsync(token);

        var instance = await context
            .Set<NativeGraphInstance>()
            .SingleAsync(token);

        context
            .Entry(instance)
            .Property<bool>("Eligible")
            .CurrentValue = false;

        var persisted = false;

        // Act
        var failure = await Record.ExceptionAsync(async () => await context.SaveGraphHostChangesAsync(
            async save =>
            {
                var saved = await context.SaveChangesAsync(save);
                persisted = true;

                return saved;
            },
            token));

        var active = await MaintenanceFixture.ScalarAsync(
            context,
            "SELECT COUNT(*) FROM `NativeGraphs` WHERE `Eligible` = 1",
            token);

        var arcs = await MaintenanceFixture.ScalarAsync(context, "SELECT COUNT(*) FROM `HostAdj_SimpleArc`", token);

        // Assert
        Assert.True(persisted, failure?.ToString());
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
    public async Task NewHostInstanceRequiresExplicitRebuildBeforeAdjacencyCoverage(
        string target,
        bool generated
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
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
            cancellationToken: token);

        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            token);

        var instance = new NativeGraphInstance
        {
            Id = generated
                ? 0
                : 31,
        };

        context.Add(instance);

        // Act
        var saved = await context.SaveGraphHostChangesAsync(save => context.SaveChangesAsync(save), token);
        var before = await MaintenanceFixture.ScalarAsync(context, "SELECT COUNT(*) FROM `HostAdj_Scope`", token);
        await context
            .Graph<GraphLocalEdgeMutationTests.LocalGraph>()
            .InGraph(instance.Id)
            .Structural()
            .RebuildAsync(token);

        var after = await MaintenanceFixture.ScalarAsync(
            context,
            "SELECT COUNT(*) FROM `HostAdj_Scope` WHERE `ActiveGeneration` IS NOT NULL AND `ActiveProof` = 1",
            token);

        var arcs = await MaintenanceFixture.ScalarAsync(context, "SELECT COUNT(*) FROM `HostAdj_SimpleArc`", token);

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
    public async Task HostNodeUpdatePreservesAllActualIncidentOriginalContributions(
        string target
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var database = await MaintenanceFixture.CreateAsync(_fixture, target, "native", false, token);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            token);

        await context
            .Graph<MaintenanceFixture.SimpleGraph>()
            .InGraph(7L)
            .Structural()
            .RebuildAsync(token);

        var node = await context
            .Set<MaintenanceFixture.Node>()
            .SingleAsync(
                row => row.GraphId == 7
                    && row.Id == "first",
                token);

        node.Payload = "updated";

        // Act
        var saved = await context.SaveGraphHostChangesAsync(save => context.SaveChangesAsync(save), token);
        var arcs = await MaintenanceFixture.ScalarAsync(context, "SELECT COUNT(*) FROM `Maint_SimpleArc`", token);
        var current = await MaintenanceFixture.ScalarAsync(
            context,
            "SELECT COUNT(*) FROM `MaintNodes` WHERE `Id` = 'first' AND `Payload` = 'updated'",
            token);

        var reaches = await context
            .Graph<MaintenanceFixture.SimpleGraph>()
            .InGraph(7L)
            .Structural()
            .CanReachAsync("first", "second", token);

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
    public async Task NewHostInstanceChildrenRequireTheExplicitInitializationBoundary(
        string target
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: token);

        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            token);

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
            save =>
            {
                called = true;

                return context.SaveChangesAsync(save);
            },
            token));

        var owners = await MaintenanceFixture.ScalarAsync(context, "SELECT COUNT(*) FROM `NativeGraphs`", token);
        var headers = await MaintenanceFixture.ScalarAsync(context, "SELECT COUNT(*) FROM `HostAdj_Scope`", token);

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
    public async Task NewHostInstanceFailurePreservesExceptionIdentityAndRestoresThePrefix(
        string target,
        bool generated
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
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
            cancellationToken: token);

        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            token);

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
            async save =>
            {
                await context.SaveChangesAsync(save);

                throw injected;
            },
            token));

        var owners = await MaintenanceFixture.ScalarAsync(context, "SELECT COUNT(*) FROM `NativeGraphs`", token);
        var headers = await MaintenanceFixture.ScalarAsync(context, "SELECT COUNT(*) FROM `HostAdj_Scope`", token);

        // Assert
        Assert.Same(injected, failure);
        Assert.Equal(GraphRollbackDisposition.ScopeRolledBackHostUsable, GraphFailures.Inspect(failure!)!.Disposition);
        Assert.Equal(0, owners);
        Assert.Equal(0, headers);
        Assert.Same(transaction, context.Database.CurrentTransaction);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    private async Task<NativeDatabase> CreateAsync(
        string target,
        CancellationToken token,
        bool original = false
    )
    {
        var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: token);

        try
        {
            await using var seed = database.CreateContext();
            await GraphLocalEdgeMutationTests.SeedAsync(seed, token);

            if (original)
            {
                await GraphLocalEdgeMutationTests.SeedOriginalAsync(seed, token);
            }

            await using var transaction = await seed.Database.BeginTransactionAsync(
                IsolationLevel.RepeatableRead,
                token);

            await seed
                .Graph<GraphLocalEdgeMutationTests.LocalGraph>()
                .InGraph(7L)
                .Structural()
                .RebuildAsync(token);

            await transaction.CommitAsync(token);

            return database;
        }
        catch
        {
            await database.DisposeAsync();

            throw;
        }
    }

    private static void Configure(
        ModelBuilder model
    )
    {
        GraphLocalEdgeMutationTests.Configure(model);
        model.HasGraph<GraphLocalEdgeMutationTests.LocalGraph>(graph =>
            graph.Adjacency(storage => storage.ToTables("HostAdj_")));
    }
}
