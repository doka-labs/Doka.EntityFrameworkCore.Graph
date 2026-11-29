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

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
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

    /// <summary>Changing an endpoint replaces the exact old contribution before publishing the new one.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task SaveGraphHostChangesAsync_HostEndpoint_UpdateReplacesTheDerivedOriginalAtomically(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken, original: true);
        await using var context = database.CreateContext();
        var edge = await context
            .Set<NativeEdge>()
            .SingleAsync(cancellationToken);

        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        edge.ToId = 3;

        // Act
        var saved = await context.SaveGraphHostChangesAsync(
            context.SaveChangesAsync,
            cancellationToken);

        var graph = context
            .Graph<GraphLocalEdgeMutationTests.LocalGraph>()
            .InGraph(7L)
            .Structural();

        var old = await graph.CanReachAsync(1L, 2L, cancellationToken);
        var current = await graph.CanReachAsync(1L, 3L, cancellationToken);
        var arcs = await MaintenanceFixture.ScalarAsync(
            context,
            "SELECT COUNT(*) FROM `HostAdj_SimpleArc`",
            cancellationToken);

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
    public async Task SaveGraphHostChangesAsync_HostDelete_RemovesTheActualDerivedContribution(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken, original: true);
        await using var context = database.CreateContext();
        var edge = await context
            .Set<NativeEdge>()
            .SingleAsync(cancellationToken);

        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        context.Remove(edge);

        // Act
        var saved = await context.SaveGraphHostChangesAsync(
            context.SaveChangesAsync,
            cancellationToken);

        var arcs = await MaintenanceFixture.ScalarAsync(
            context,
            "SELECT COUNT(*) FROM `HostAdj_SimpleArc`",
            cancellationToken);

        var originals = await context
            .Set<NativeEdge>()
            .CountAsync(cancellationToken);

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
    public async Task SaveGraphHostChangesAsync_AConflictingHostBatch_RestoresTheWholeOriginalAndDerivedPrefix(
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
            context.SaveChangesAsync,
            cancellationToken));

        var originals =
            await MaintenanceFixture.ScalarAsync(context, "SELECT COUNT(*) FROM `NativeEdges`", cancellationToken);

        var arcs = await MaintenanceFixture.ScalarAsync(
            context,
            "SELECT COUNT(*) FROM `HostAdj_SimpleArc`",
            cancellationToken);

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
    public async Task SaveGraphHostChangesAsync_AHostFailureAfterEfExecution_PreservesIdentityAndRollsBackBothRelations(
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
            async saveCancellationToken =>
            {
                await context.SaveChangesAsync(saveCancellationToken);

                throw injected;
            },
            cancellationToken));

        var originals =
            await MaintenanceFixture.ScalarAsync(context, "SELECT COUNT(*) FROM `NativeEdges`", cancellationToken);

        var arcs = await MaintenanceFixture.ScalarAsync(
            context,
            "SELECT COUNT(*) FROM `HostAdj_SimpleArc`",
            cancellationToken);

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
    public async Task RemoveAsync_Host_UpdateAndLocalRemoveWaitOnTheOriginalWithoutLosingAtomicity(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken, original: true);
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
        await WriterReadBasisFixture.OpenOwnedSessionAsync(audit, WriterSnapshotProfile.Default, cancellationToken);
        await host.Database.OpenConnectionAsync(cancellationToken);
        await writer.Database.OpenConnectionAsync(cancellationToken);
        var strictSnapshot = await MySqlTestSessionFacts.ReadSnapshotProfileAsync(host, cancellationToken);
        await using var hostTransaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        await using var writerTransaction = await writer.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var original = await host
            .Set<NativeEdge>()
            .SingleAsync(cancellationToken);

        original.ToId = 3;
        var holder = ((MySqlConnection)writer.Database.GetDbConnection()).ServerThread;
        var waiter = ((MySqlConnection)host.Database.GetDbConnection()).ServerThread;
        using var watchdog = TestExecutionPolicy.CreateWatchdog(cancellationToken);
        Task<int>? pending = null;
        WriterLockWaitObservation? blocked;
        Exception? failure;

        // Act
        try
        {
            await writer
                .Graph<GraphLocalEdgeMutationTests.LocalGraph>()
                .InGraph(7L)
                .Mutations()
                .Edge(1L, 2L)
                .RemoveAsync(cancellationToken);

            // WHY: The awaited mutation or Host-save operation finishes its callback before this context is disposed.
            // ReSharper disable once AccessToDisposedClosure
            pending = host.SaveGraphHostChangesAsync(
                host.SaveChangesAsync,
                watchdog.Token);

            blocked = await WriterReadBasisFixture.WaitForLockAsync(audit, pending, waiter, holder, watchdog.Token);
            await writerTransaction.CommitAsync(cancellationToken);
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
        await oracle.Database.OpenConnectionAsync(cancellationToken);
        var originals =
            await MaintenanceFixture.ScalarAsync(oracle, "SELECT COUNT(*) FROM `NativeEdges`", cancellationToken);

        var arcs = await MaintenanceFixture.ScalarAsync(
            oracle,
            "SELECT COUNT(*) FROM `HostAdj_SimpleArc`",
            cancellationToken);

        var hostActive = await MySqlTestSessionFacts.ReadTransactionActiveAsync(host, cancellationToken);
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

            Assert.Equal(GraphRollbackDisposition.HostAlreadyRolledBack, GraphFailures.Inspect(failure)!.Disposition);
            Assert.False(hostActive);
        }
        else
        {
            // WHY: Strict snapshot defaults differ between MariaDB versions and is absent on MySQL.
            // Without it, the current locking read sees the deletion and EF rejects the zero-row UPDATE.
            Assert.IsType<DbUpdateConcurrencyException>(failure);
            Assert.Equal(
                GraphRollbackDisposition.ScopeRolledBackHostUsable,
                GraphFailures.Inspect(failure)!.Disposition);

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
    public async Task PrepareEnvelopesAsync_HostEnvelopeBudgetBoundaries_BalancePartiallyAcquiredNativeOwners(
        string target,
        int capacity
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        context.Add(
            new NativeEdge
            {
                GraphId = 7,
                FromId = 1,
                ToId = 2,
                TenantId = 1,
                Enabled = true,
            });

        var execution =
            new GraphExecutionScope(new GraphQueryOptions { MaxRetainedSearchStates = 4096 }, cancellationToken);

        using var plan = GraphHostMutationPlan.Create(context, execution);
        plan.CaptureEntries();
        var binding = GraphBinding.Create(context, typeof(GraphLocalEdgeMutationTests.LocalGraph));
        var boundary = new MySqlGraphMutationBoundary();
        await using var frame =
            await MySqlGraphMutationScope.OpenAsync(binding, execution, boundary, cancellationToken);

        frame.BindHostDefinitions([binding]);
        var baseline = execution.RetainedRecords!.Value;
        var filler = 4096L - baseline - capacity;
        execution.Retain(filler);
        Exception? failure;

        // Act
        using (var transition = new MySqlGraphAdjacencyHostSave(frame, plan, _ => binding))
        {
            failure = await Record.ExceptionAsync(async () =>
                await transition.PrepareEnvelopesAsync(null, cancellationToken));
        }

        var after = execution.RetainedRecords;
        execution.Release(filler);
        if (failure is null)
        {
            await frame.CompleteAsync(cancellationToken);
        }
        else
        {
            await frame.CompensateAsync(failure, cancellationToken);
        }

        // WHY: The Act phase deliberately closes plan before if (capacity < 6) and the subsequent
        // native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act phase
        // throws.
        // ReSharper disable once DisposeOnUsingVariable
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
    public async Task SaveGraphHostChangesAsync_HostOriginalScope_MovePreservesEfImmutableKeyContractAndBothScopes(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken, original: true);
        await using var context = database.CreateContext();
        await context.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO `NativeGraphs` (`Id`)
            VALUES (8);INSERT INTO `NativeNodes` (`GraphId`,`Id`,`TenantId`,`Enabled`)
            VALUES (8,1,0,1),(8,2,0,1)
            """,
            cancellationToken);

        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        await context
            .Graph<GraphLocalEdgeMutationTests.LocalGraph>()
            .InGraph(8L)
            .Structural()
            .RebuildAsync(cancellationToken);

        var original = await context
            .Set<NativeEdge>()
            .SingleAsync(cancellationToken);

        original.GraphId = 8;

        // Act
        var failure = await Record.ExceptionAsync(async () => await context.SaveGraphHostChangesAsync(
            context.SaveChangesAsync,
            cancellationToken));

        var previous = await context
            .Graph<GraphLocalEdgeMutationTests.LocalGraph>()
            .InGraph(7L)
            .Structural()
            .CanReachAsync(1L, 2L, cancellationToken);

        var current = await context
            .Graph<GraphLocalEdgeMutationTests.LocalGraph>()
            .InGraph(8L)
            .Structural()
            .CanReachAsync(1L, 2L, cancellationToken);

        var arcs = await MaintenanceFixture.ScalarAsync(
            context,
            "SELECT COUNT(*) FROM `HostAdj_SimpleArc`",
            cancellationToken);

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
                .SingleAsync(cancellationToken)).GraphId);

        Assert.Same(transaction, context.Database.CurrentTransaction);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Preserves genuine EF preparation failure and releases the coordinator for a later save.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task ExecuteAsync_HostKeyPreparationFailure_PreservesPrimaryCleanupAndCoordinatorReuse(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken, original: true);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var original = await context
            .Set<NativeEdge>()
            .SingleAsync(cancellationToken);

        original.GraphId = 8;
        var execution =
            new GraphExecutionScope(new GraphQueryOptions { MaxRetainedSearchStates = 4096 }, cancellationToken);

        var coordinator = context.GetService<GraphHostSaveCoordinator>();
        var commands = database.Probe.Commands.Count;
        var calls = 0;

        // Act
        var failure = await Record.ExceptionAsync(() => coordinator.ExecuteAsync(
            context,
            execution,
            saveCancellationToken =>
            {
                calls++;

                // WHY: The awaited mutation or Host-save operation finishes its callback before this context is
                // disposed.
                // ReSharper disable once AccessToDisposedClosure
                return context.SaveChangesAsync(saveCancellationToken);
            },
            cancellationToken));

        var afterFailure = database.Probe.Commands.Count;
        original.GraphId = 7;
        context.ChangeTracker.DetectChanges();
        var recovered =
            await context.SaveGraphHostChangesAsync(
                context.SaveChangesAsync,
                cancellationToken);

        var stored = await context
            .Set<NativeEdge>()
            .AsNoTracking()
            .SingleAsync(cancellationToken);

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
    public async Task ExecuteAsync_CaughtHostKeyPreparationFailure_PreservesPrimaryAndRestoresGroup(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken, original: true);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var original = await context
            .Set<NativeEdge>()
            .SingleAsync(cancellationToken);

        var writer = context
            .Graph<GraphLocalEdgeMutationTests.LocalGraph>()
            .InGraph(7L)
            .Mutations();

        Exception? captured = null;
        var calls = 0;

        // Act
        var failure = await Record.ExceptionAsync(() => writer.ExecuteAsync(
            async (children, callbackCancellationToken) =>
            {
                await children.AddEdgeAsync(1L, 3L, callbackCancellationToken);
                original.GraphId = 8;

                // WHY: The awaited mutation or Host-save operation finishes its callback before this context is
                // disposed.
                // ReSharper disable once AccessToDisposedClosure
                captured = await Record.ExceptionAsync(() => context.SaveGraphHostChangesAsync(
                    saveCancellationToken =>
                    {
                        calls++;

                        // WHY: The awaited mutation or Host-save operation finishes its callback before this context is
                        // disposed.
                        // ReSharper disable once AccessToDisposedClosure
                        return context.SaveChangesAsync(saveCancellationToken);
                    },
                    callbackCancellationToken));
            },
            cancellationToken));

        var stored = await context
            .Set<NativeEdge>()
            .AsNoTracking()
            .ToListAsync(cancellationToken);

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
    public async Task SaveGraphHostChangesAsync_HostInsert_UpdatesEveryGenuineRetainedCompatibleGeneration(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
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
        var cloneSql = $$"""
            INSERT INTO `HostAdj_Generation` ({{targetColumns}})
            SELECT {{sourceColumns}}
            FROM `HostAdj_Generation`
            WHERE `Generation` = 1;UPDATE `HostAdj_Scope` SET `NextGeneration` = 3
            """;

        await context.Database.ExecuteSqlRawAsync(cloneSql, cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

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
        await context.SaveGraphHostChangesAsync(
            context.SaveChangesAsync,
            cancellationToken);

        var arcs = await MaintenanceFixture.ScalarAsync(
            context,
            "SELECT COUNT(*) FROM `HostAdj_SimpleArc`",
            cancellationToken);

        var represented = await MaintenanceFixture.ScalarAsync(
            context,
            "SELECT COUNT(DISTINCT `Generation`) FROM `HostAdj_SimpleArc`",
            cancellationToken);

        var reaches = await context
            .Graph<GraphLocalEdgeMutationTests.LocalGraph>()
            .InGraph(7L)
            .Structural()
            .CanReachAsync(1L, 2L, cancellationToken);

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
        var saved = await context.SaveGraphHostChangesAsync(
            context.SaveChangesAsync,
            cancellationToken);

        var before =
            await MaintenanceFixture.ScalarAsync(context, "SELECT COUNT(*) FROM `HostAdj_Scope`", cancellationToken);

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

        node.Payload = "updated";

        // Act
        var saved = await context.SaveGraphHostChangesAsync(
            context.SaveChangesAsync,
            cancellationToken);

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

        var owners =
            await MaintenanceFixture.ScalarAsync(context, "SELECT COUNT(*) FROM `NativeGraphs`", cancellationToken);

        var headers =
            await MaintenanceFixture.ScalarAsync(context, "SELECT COUNT(*) FROM `HostAdj_Scope`", cancellationToken);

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

        var owners =
            await MaintenanceFixture.ScalarAsync(context, "SELECT COUNT(*) FROM `NativeGraphs`", cancellationToken);

        var headers =
            await MaintenanceFixture.ScalarAsync(context, "SELECT COUNT(*) FROM `HostAdj_Scope`", cancellationToken);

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
        CancellationToken cancellationToken,
        bool original = false
    )
    {
        var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        try
        {
            await using var seed = database.CreateContext();
            await GraphLocalEdgeMutationTests.SeedAsync(seed, cancellationToken);

            if (original)
            {
                await GraphLocalEdgeMutationTests.SeedOriginalAsync(seed, cancellationToken);
            }

            await using var transaction = await seed.Database.BeginTransactionAsync(
                IsolationLevel.RepeatableRead,
                cancellationToken);

            await seed
                .Graph<GraphLocalEdgeMutationTests.LocalGraph>()
                .InGraph(7L)
                .Structural()
                .RebuildAsync(cancellationToken);

            await transaction.CommitAsync(cancellationToken);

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
