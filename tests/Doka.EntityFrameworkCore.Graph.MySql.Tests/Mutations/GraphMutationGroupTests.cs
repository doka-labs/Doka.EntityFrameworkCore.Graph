namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Exercises one real atomic boundary, scoped effects and exact initial-to-final relations.</summary>
public sealed class GraphMutationGroupTests
{
    private static readonly long[] s_expectedLong3L = new[] { 3L };
    private readonly GraphDatabaseFixture _fixture;

    public GraphMutationGroupTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Gets empty explicit Host saves with and without an ordinary selected proof footprint.</summary>
    public static TheoryData<string, bool> EmptySaveCases
    {
        get
        {
            var cases = new TheoryData<string, bool>();

            foreach (var target in MariaDbTarget.Selected())
            {
                cases.Add(target.Alias, false);
                cases.Add(target.Alias, true);
            }

            return cases;
        }
    }

    /// <summary>Gets ordinary and selected-model business saves with independent success/failure outcomes.</summary>
    public static TheoryData<string, bool, bool> BusinessCases
    {
        get
        {
            var cases = new TheoryData<string, bool, bool>();

            foreach (var target in MariaDbTarget.Selected())
            {
                cases.Add(target.Alias, false, false);
                cases.Add(target.Alias, false, true);
                cases.Add(target.Alias, true, false);
                cases.Add(target.Alias, true, true);
            }

            return cases;
        }
    }

    /// <summary>Records verified direct changes and expires borrowed effect sources after their callback.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task DirectEffectsKeepOrderNoopsAndHandlingLifetime(
        string target
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            GraphLocalEdgeMutationTests.Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: token);

        await using var setup = database.CreateContext();
        await GraphLocalEdgeMutationTests.SeedAsync(setup, token);
        await using var host = database.CreateContext();
        await using var transaction = await host.Database.BeginTransactionAsync(token);
        var writer = host
            .Graph<GraphLocalEdgeMutationTests.LocalGraph>()
            .InGraph(7L)
            .Mutations();

        GraphEffectSet<GraphDirectEdgeChange<long, long, SimpleEdgeKey<long>>>? borrowed = null;
        List<GraphDirectEdgeChange<long, long, SimpleEdgeKey<long>>>? owned = null;
        long count = -1;

        // Act
        var receipt = await writer
            .WithDirectChanges()
            .ExecuteAsync(
                async (children, cancellation) =>
                {
                    await children.AddEdgeAsync(1L, 2L, cancellation);
                    await children.AddEdgeAsync(1L, 2L, cancellation);
                    await children
                        .Edge(1L, 2L)
                        .RemoveAsync(cancellation);
                },
                async (effects, cancellation) =>
                {
                    borrowed = effects.DirectEdges!;
                    count = await borrowed.LongCountAsync(cancellation);
                    owned = await borrowed
                        .Where(change => change.Kind == GraphDirectEdgeChangeKind.Added)
                        .ToListAsync(cancellation);
                },
                token);

        var expired = await Record.ExceptionAsync(() => borrowed!.LongCountAsync(token));
        var stored = await host
            .Set<NativeEdge>()
            .CountAsync(token);

        // Assert
        Assert.Equal(3L, receipt.CompletedOperationCount);
        Assert.True(receipt.HasDirectChanges);
        Assert.Equal(2L, count);
        Assert.NotNull(owned);
        Assert.Single(owned);
        Assert.Equal(0L, owned[0].OperationIndex);
        Assert.Equal(1L, owned[0].Edge.Source);
        Assert.Equal(2L, owned[0].Edge.Target);
        Assert.IsType<ObjectDisposedException>(expired);
        Assert.Equal(0, stored);
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    /// <summary>Restores all completed children when the consume callback fails after actual native writes.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ConsumeFailureRestoresCompletePrefixAndOriginalFailure(
        string target
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            GraphLocalEdgeMutationTests.Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: token);

        await using var setup = database.CreateContext();
        await GraphLocalEdgeMutationTests.SeedAsync(setup, token);
        await using var host = database.CreateContext();
        await using var transaction = await host.Database.BeginTransactionAsync(token);
        await host.Database.ExecuteSqlRawAsync("UPDATE `NativeNodes` SET `Payload`='host-before' WHERE `Id`=3", token);
        var writer = host
            .Graph<GraphLocalEdgeMutationTests.LocalGraph>()
            .InGraph(7L)
            .Mutations();

        var original = new InvalidOperationException("Injected failure after complete child effects.");

        // Act
        var failure = await Record.ExceptionAsync(() => writer
            .WithDirectChanges()
            .ExecuteAsync(
                async (children, cancellation) =>
                {
                    await children.AddEdgeAsync(1L, 2L, cancellation);
                    await children.AddEdgeAsync(2L, 3L, cancellation);
                },
                (_, _) => throw original,
                token));

        var count = await host
            .Set<NativeEdge>()
            .CountAsync(token);

        var sentinel = await host
            .Set<NativeNode>()
            .Where(row => row.Id == 3L)
            .Select(row => row.Payload)
            .SingleAsync(token);

        var info = GraphFailures.Inspect(original);

        // Assert
        Assert.Same(original, failure);
        Assert.Equal(0, count);
        Assert.Equal("host-before", sentinel);
        Assert.NotNull(info);
        Assert.Equal(GraphRollbackDisposition.ScopeRolledBackHostUsable, info.Disposition);
        Assert.Empty(info.CleanupFailures);
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    /// <summary>Does not allow a caught failed child to publish a successful atomic group.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task CaughtChildFailurePoisonRestoresPrecedingChildren(
        string target
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            GraphLocalEdgeMutationTests.Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: token);

        await using var setup = database.CreateContext();
        await GraphLocalEdgeMutationTests.SeedAsync(setup, token);
        await using var host = database.CreateContext();
        await using var transaction = await host.Database.BeginTransactionAsync(token);
        var writer = host
            .Graph<GraphLocalEdgeMutationTests.LocalGraph>()
            .InGraph(7L)
            .Mutations();

        Exception? caught = null;

        // Act
        var failure = await Record.ExceptionAsync(() => writer.ExecuteAsync(
            async (children, cancellation) =>
            {
                await children.AddEdgeAsync(1L, 2L, cancellation);
                caught = await Record.ExceptionAsync(() => children.AddEdgeAsync(2L, 99L, cancellation));
            },
            token));

        var count = await host
            .Set<NativeEdge>()
            .CountAsync(token);

        var info = GraphFailures.Inspect(failure!);

        // Assert
        Assert.NotNull(caught);
        Assert.Same(caught, failure);
        Assert.Equal(0, count);
        Assert.NotNull(info);
        Assert.Equal(GraphRollbackDisposition.ScopeRolledBackHostUsable, info.Disposition);
        Assert.Empty(info.CleanupFailures);
    }

    /// <summary>Compares the initial and final relation rather than unioning per-child reachability effects.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task DeltaUsesExactNetRelationAndRetainsNativeFilterProjection(
        string target
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            GraphLocalEdgeMutationTests.Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: token);

        await using var setup = database.CreateContext();
        await GraphLocalEdgeMutationTests.SeedAsync(setup, token);
        await GraphLocalEdgeMutationTests.SeedOriginalAsync(setup, token);
        await using var host = database.CreateContext();
        await using var transaction = await host.Database.BeginTransactionAsync(token);
        var writer = host
            .Graph<GraphLocalEdgeMutationTests.LocalGraph>()
            .InGraph(7L)
            .Mutations();

        long added = -1;
        long removed = -1;
        List<long>? targets = null;

        // Act
        var receipt = await writer
            .WithReachabilityDelta(
                writer
                    .ReachabilityDelta()
                    .Structural())
            .ExecuteAsync(
                async (children, cancellation) =>
                {
                    await children
                        .Edge(1L, 2L)
                        .RemoveAsync(cancellation);

                    await children.AddEdgeAsync(1L, 2L, cancellation);
                    await children.AddEdgeAsync(2L, 3L, cancellation);
                },
                async (effects, cancellation) =>
                {
                    added = await effects.Reachability!.Added.LongCountAsync(cancellation);
                    removed = await effects.Reachability.Removed.LongCountAsync(cancellation);
                    targets = await effects
                        .Reachability
                        .Added
                        .Where(change => change.Source.Key == 1L)
                        .Select(change => change.Target.Key)
                        .ToListAsync(cancellation);
                },
                token);

        // Assert
        Assert.Equal(3L, receipt.CompletedOperationCount);
        Assert.True(receipt.HasDirectChanges);
        Assert.Equal(2L, added);
        Assert.Equal(0L, removed);
        Assert.NotNull(targets);
        Assert.Equal(s_expectedLong3L, targets);
    }

    /// <summary>Uses current locking reads under explicit native OFF and preserves qualified ON abort facts.</summary>
    [Theory]
    [MemberData(nameof(GraphMutationRollbackTests.OriginalEffects), MemberType = typeof(GraphMutationRollbackTests))]
    public async Task DeltaCurrentBeforeImageObeysActualNativeSnapshotProfile(
        string target,
        bool snapshot
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            GraphLocalEdgeMutationTests.Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: token);

        await using var setup = database.CreateContext();
        await GraphLocalEdgeMutationTests.SeedAsync(setup, token);
        await using var host = database.CreateContext();
        await host.Database.OpenConnectionAsync(token);
        await MySqlTestSessionFacts.ApplySnapshotProfileAsync(host, snapshot, token);
        await using var transaction = await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, token);
        var oldCount = await host
            .Set<NativeEdge>()
            .CountAsync(token);

        await GraphLocalEdgeMutationTests.SeedOriginalAsync(setup, token);
        var writer = host
            .Graph<GraphLocalEdgeMutationTests.LocalGraph>()
            .InGraph(7L)
            .Mutations();

        List<GraphReachabilityChange<long, long>>? lost = null;
        var workStarted = false;

        // Act
        var failure = await Record.ExceptionAsync(() => writer
            .WithReachabilityDelta(
                writer
                    .ReachabilityDelta()
                    .Structural())
            .ExecuteAsync(
                async (children, cancellation) =>
                {
                    workStarted = true;
                    await children
                        .Edge(1L, 2L)
                        .RemoveAsync(cancellation);
                },
                async (effects, cancellation) => lost = await effects.Reachability!.Removed.ToListAsync(cancellation),
                token));

        // Assert
        Assert.Equal(0, oldCount);

        if (snapshot && database.Target.IsMariaDb)
        {
            Assert.Equal(
                1020,
                Assert.IsType<MySqlException>(failure)
                    .Number);

            Assert.False(workStarted);
            Assert.Null(lost);
            Assert.Equal(GraphRollbackDisposition.HostAlreadyRolledBack, GraphFailures.Inspect(failure!)!.Disposition);
        }
        else
        {
            Assert.Null(failure);
            Assert.True(workStarted);
            Assert.NotNull(lost);
            Assert.Single(lost);
            Assert.Equal(1L, lost[0].Source.Key);
            Assert.Equal(2L, lost[0].Target.Key);
        }
    }

    /// <summary>Quiesces an abandoned native effect reader before completing the outer boundary.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task AbandonedEffectReaderClosesBeforeBoundaryCompletion(
        string target
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            GraphLocalEdgeMutationTests.Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: token);

        await using var setup = database.CreateContext();
        await GraphLocalEdgeMutationTests.SeedAsync(setup, token);
        await using var host = database.CreateContext();
        await using var transaction = await host.Database.BeginTransactionAsync(token);
        var writer = host
            .Graph<GraphLocalEdgeMutationTests.LocalGraph>()
            .InGraph(7L)
            .Mutations();

        IAsyncEnumerator<IReadOnlyList<GraphReachabilityChange<long, long>>>? abandoned = null;
        var first = false;

        // Act
        await writer
            .WithReachabilityDelta(
                writer
                    .ReachabilityDelta()
                    .Structural())
            .ExecuteAsync(
                async (children, cancellation) =>
                {
                    await children.AddEdgeAsync(1L, 2L, cancellation);
                    await children.AddEdgeAsync(2L, 3L, cancellation);
                },
                async (effects, cancellation) =>
                {
                    abandoned = effects.Reachability!
                        .Added
                        .ReadBatchesAsync(1, cancellation)
                        .GetAsyncEnumerator(cancellation);

                    first = await abandoned.MoveNextAsync();
                },
                token);

        var stored = await host
            .Set<NativeEdge>()
            .CountAsync(token);

        var expired = await Record.ExceptionAsync(async () => await abandoned!.MoveNextAsync());
        await abandoned!.DisposeAsync();

        // Assert
        Assert.True(first);
        Assert.Equal(2, stored);
        Assert.IsType<ObjectDisposedException>(expired);
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    /// <summary>Borrows the real EF child for unselected business fields and generated journal output.</summary>
    [Theory]
    [MemberData(nameof(BusinessCases))]
    public async Task UnselectedBusinessSaveInsideConsumeSharesAtomicBoundary(
        string target,
        bool selectedModel,
        bool fail
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            selectedModel
                ? ConfigureBusiness
                : ConfigureOrdinaryBusiness,
            accessRuleFilter: selectedModel,
            hostFilters: false,
            cancellationToken: token);

        await using var setup = database.CreateContext();
        if (selectedModel)
        {
            await GraphLocalEdgeMutationTests.SeedProofAsync(setup, advance: true, token);
        }
        else
        {
            await GraphLocalEdgeMutationTests.SeedAsync(setup, token);
        }

        await using var host = database.CreateContext();
        await using var transaction = await host.Database.BeginTransactionAsync(token);
        var business = await host
            .Set<NativeNode>()
            .SingleAsync(row => row.Id == 3L, token);

        var before = business.Payload;
        var writer = selectedModel
            ? host
                .Graph<GraphLocalEdgeMutationTests.LocalProofGraph>()
                .InGraph(7L)
                .Mutations()
            : host
                .Graph<GraphLocalEdgeMutationTests.LocalGraph>()
                .InGraph(7L)
                .Mutations();

        var original = new InvalidOperationException("Injected failure after actual unselected Host persistence.");
        var journal = new GroupBusinessJournal { Message = "business-effect" };
        long generated = 0;
        long direct = -1;

        // Act
        var failure = await Record.ExceptionAsync(() => writer
            .WithDirectChanges()
            .ExecuteAsync(
                async (children, cancellation) => await children.AddEdgeAsync(1L, 2L, cancellation),
                async (effects, cancellation) =>
                {
                    direct = await effects.DirectEdges!.LongCountAsync(cancellation);
                    business.Payload = "host-business";
                    host.Add(journal);
                    await host.SaveGraphHostChangesAsync(inner => host.SaveChangesAsync(inner), cancellation);
                    generated = journal.Id;
                    business.Payload = "host-business-final";
                    await host.SaveGraphHostChangesAsync(inner => host.SaveChangesAsync(inner), cancellation);

                    if (fail)
                    {
                        throw original;
                    }
                },
                token));

        var edges = await host
            .Set<NativeEdge>()
            .CountAsync(token);

        var journals = await host
            .Set<GroupBusinessJournal>()
            .AsNoTracking()
            .CountAsync(token);

        var stored = await host
            .Set<NativeNode>()
            .AsNoTracking()
            .Where(row => row.Id == 3L)
            .Select(row => row.Payload)
            .SingleAsync(token);

        // Assert
        Assert.True(generated > 0, failure?.ToString());
        Assert.Equal(generated, journal.Id);
        Assert.Equal(1L, direct);
        Assert.Equal(
            fail
                ? 0
                : 1,
            edges);

        Assert.Equal(
            fail
                ? 0
                : 1,
            journals);

        Assert.Equal(
            fail
                ? before
                : "host-business-final",
            stored);

        Assert.Same(transaction, host.Database.CurrentTransaction);

        if (fail)
        {
            Assert.Same(original, failure);
            Assert.Equal(
                GraphRollbackDisposition.ScopeRolledBackHostUsable,
                GraphFailures.Inspect(original)!.Disposition);
        }
        else
        {
            Assert.Null(failure);
        }
    }

    /// <summary>Accepts genuine EF zero-write saves without manufacturing batch execution or graph changes.</summary>
    [Theory]
    [MemberData(nameof(EmptySaveCases))]
    public async Task EmptyHostSavesInsideGroupPreserveNoopAndActualTransaction(
        string target,
        bool selectedModel
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            selectedModel
                ? ConfigureBusiness
                : ConfigureOrdinaryBusiness,
            accessRuleFilter: selectedModel,
            hostFilters: false,
            cancellationToken: token);

        await using var setup = database.CreateContext();

        if (selectedModel)
        {
            await GraphLocalEdgeMutationTests.SeedProofAsync(setup, advance: true, token);
        }
        else
        {
            await GraphLocalEdgeMutationTests.SeedAsync(setup, token);
        }

        await using var host = database.CreateContext();
        await using var transaction = await host.Database.BeginTransactionAsync(token);
        var writer = selectedModel
            ? host
                .Graph<GraphLocalEdgeMutationTests.LocalProofGraph>()
                .InGraph(7L)
                .Mutations()
            : host
                .Graph<GraphLocalEdgeMutationTests.LocalGraph>()
                .InGraph(7L)
                .Mutations();

        var before = await host
            .Set<NativeNode>()
            .CountAsync(token);

        var first = -1;
        var second = -1;
        long direct = -1;

        // Act
        var receipt = await writer
            .WithDirectChanges()
            .ExecuteAsync(
                async (_, cancellation) =>
                {
                    first = await host.SaveGraphHostChangesAsync(inner => host.SaveChangesAsync(inner), cancellation);
                    second = await host.SaveGraphHostChangesAsync(inner => host.SaveChangesAsync(inner), cancellation);
                },
                async (effects, cancellation) => direct = await effects.DirectEdges!.LongCountAsync(cancellation),
                token);

        var nodes = await host
            .Set<NativeNode>()
            .CountAsync(token);

        var edges = await host
            .Set<NativeEdge>()
            .CountAsync(token);

        var journals = await host
            .Set<GroupBusinessJournal>()
            .CountAsync(token);

        // Assert
        Assert.Equal(0, first);
        Assert.Equal(0, second);
        Assert.Equal(0L, direct);
        Assert.Equal(0L, receipt.CompletedOperationCount);
        Assert.False(receipt.HasDirectChanges);
        Assert.Equal(before, nodes);
        Assert.Equal(0, edges);
        Assert.Equal(0, journals);
        Assert.False(host.ChangeTracker.HasChanges());
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    /// <summary>Filters direct events through actual native collation and retains every operation's effect.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task DirectEffectFiltersCountsAndProjectionUseNativeKeyDomains(
        string target
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            NativeGraphDefinitions.ConfigureConverted,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: token);

        await using (var setup = database.CreateContext())
        {
            setup.Add(new NativeGraphInstance { Id = 7L });
            setup.AddRange(
                new NativeConvertedNode
                {
                    GraphId = 7L,
                    Id = new NativeCode("Caf\u00e9"),
                },
                new NativeConvertedNode
                {
                    GraphId = 7L,
                    Id = new NativeCode("Fin"),
                });

            await setup.SaveChangesAsync(token);
        }

        await using var host = database.CreateContext();
        await using var transaction = await host.Database.BeginTransactionAsync(token);
        var writer = host
            .Graph<NativeConvertedGraph>()
            .InGraph(7L)
            .Mutations();

        var source = new NativeCode("CAFE");
        var destination = new NativeCode("FIN");
        long count = -1;
        List<NativeCode>? projected = null;
        var first = false;
        using var observation = database.Probe.Observe();

        // Act
        var receipt = await writer
            .WithDirectChanges()
            .ExecuteAsync(
                async (children, cancellation) =>
                {
                    await children.AddEdgeAsync(source, destination, cancellation);
                    await children
                        .Edge(source, destination)
                        .RemoveAsync(cancellation);

                    await children.AddEdgeAsync(source, destination, cancellation);
                },
                async (effects, cancellation) =>
                {
                    var selected = effects.DirectEdges!.Where(change => change.Edge.Source == source
                        && change.Edge.Graph.Key == 7L);

                    count = await selected.LongCountAsync(cancellation);
                    projected = await selected
                        .Where(change => change.Kind == GraphDirectEdgeChangeKind.Added)
                        .Select(change => change.Edge.Target)
                        .ToListAsync(cancellation);

                    await using var reader = selected
                        .ReadBatchesAsync(1, cancellation)
                        .GetAsyncEnumerator(cancellation);

                    first = await reader.MoveNextAsync();
                },
                token);

        var stored = await host
            .Set<NativeConvertedEdge>()
            .CountAsync(token);

        // Assert
        Assert.Equal(3L, receipt.CompletedOperationCount);
        Assert.Equal(3L, count);
        Assert.True(first);
        Assert.NotNull(projected);
        Assert.Equal(new[] { new NativeCode("Fin"), new NativeCode("Fin") }, projected);
        Assert.Equal(1, stored);
        Assert.Contains(
            database.Probe.Commands,
            command => command.Sql.Contains("COUNT(", StringComparison.Ordinal)
                && command.Sql.Contains("S0", StringComparison.Ordinal));

        Assert.Contains(
            database.Probe.Commands,
            command => command.Sql.Contains(
                    "EffectOperation",
                    StringComparison.Ordinal)
                && command.Sql.Contains("WHERE", StringComparison.Ordinal));

        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
    }

    private static void ConfigureOrdinaryBusiness(
        ModelBuilder model
    )
    {
        GraphLocalEdgeMutationTests.Configure(model);
        ConfigureJournal(model);
    }

    private static void ConfigureBusiness(
        ModelBuilder model
    )
    {
        GraphLocalEdgeMutationTests.ConfigureProof(model);
        ConfigureJournal(model);
    }

    private static void ConfigureJournal(
        ModelBuilder model
    )
    {
        model
            .Entity<GroupBusinessJournal>()
            .ToTable("GroupBusinessJournal")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<GroupBusinessJournal>()
            .Property(row => row.Id)
            .ValueGeneratedOnAdd();

        model
            .Entity<GroupBusinessJournal>()
            .Property(row => row.Message)
            .HasMaxLength(80);
    }

    private sealed class GroupBusinessJournal
    {
        public long Id { get; set; }
        public string Message { get; set; } = string.Empty;
    }
}
