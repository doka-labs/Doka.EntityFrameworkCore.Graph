namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Exercises one real atomic boundary, scoped effects and exact initial-to-final relations.</summary>
public sealed class GraphMutationGroupTests
{
    private static readonly long[] s_expectedLong3L = [3L];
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

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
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

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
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
    public async Task ExecuteAsync_DirectEffects_KeepOrderNoopsAndHandlingLifetime(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            GraphLocalEdgeMutationTests.Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var setup = database.CreateContext();
        await GraphLocalEdgeMutationTests.SeedAsync(setup, cancellationToken);
        await using var host = database.CreateContext();
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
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
                async (children, callbackCancellationToken) =>
                {
                    await children.AddEdgeAsync(1L, 2L, callbackCancellationToken);
                    await children.AddEdgeAsync(1L, 2L, callbackCancellationToken);
                    await children
                        .Edge(1L, 2L)
                        .RemoveAsync(callbackCancellationToken);
                },
                async (effects, callbackCancellationToken) =>
                {
                    borrowed = effects.DirectEdges!;
                    count = await borrowed.LongCountAsync(callbackCancellationToken);
                    owned = await borrowed
                        .Where(change => change.Kind == GraphDirectEdgeChangeKind.Added)
                        .ToListAsync(callbackCancellationToken);
                },
                cancellationToken);

        var expired = await Record.ExceptionAsync(() => borrowed!.LongCountAsync(cancellationToken));
        var stored = await host
            .Set<NativeEdge>()
            .CountAsync(cancellationToken);

        // Assert
        Assert.Equal(3L, receipt.CompletedOperationCount);
        Assert.True(receipt.HasDirectChanges);
        Assert.Equal(2L, count);
        Assert.NotNull(owned);
        var ownedDelta = Assert.Single(owned);
        Assert.Equal(0L, ownedDelta.OperationIndex);
        Assert.Equal(1L, ownedDelta.Edge.Source);
        Assert.Equal(2L, ownedDelta.Edge.Target);
        Assert.Equal(
            GraphErrorCode.LifetimeExpired,
            Assert.IsType<GraphException>(expired)
                .Code);

        Assert.Equal(0, stored);
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    /// <summary>Restores all completed children when the consume callback fails after actual native writes.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ExecuteAsync_ConsumeFailure_RestoresCompletePrefixAndOriginalFailure(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            GraphLocalEdgeMutationTests.Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var setup = database.CreateContext();
        await GraphLocalEdgeMutationTests.SeedAsync(setup, cancellationToken);
        await using var host = database.CreateContext();
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        await host.Database.ExecuteSqlRawAsync(
            "UPDATE `NativeNodes` SET `Payload`='host-before' WHERE `Id`=3",
            cancellationToken);

        var writer = host
            .Graph<GraphLocalEdgeMutationTests.LocalGraph>()
            .InGraph(7L)
            .Mutations();

        var original = new InvalidOperationException("Injected failure after complete child effects.");

        // Act
        var failure = await Record.ExceptionAsync(() => writer
            .WithDirectChanges()
            .ExecuteAsync(
                async (children, callbackCancellationToken) =>
                {
                    await children.AddEdgeAsync(1L, 2L, callbackCancellationToken);
                    await children.AddEdgeAsync(2L, 3L, callbackCancellationToken);
                },
                (_, _) => throw original,
                cancellationToken));

        var count = await host
            .Set<NativeEdge>()
            .CountAsync(cancellationToken);

        var sentinel = await host
            .Set<NativeNode>()
            .Where(row => row.Id == 3L)
            .Select(row => row.Payload)
            .SingleAsync(cancellationToken);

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
    public async Task ExecuteAsync_CaughtChildFailurePoison_RestoresPrecedingChildren(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            GraphLocalEdgeMutationTests.Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var setup = database.CreateContext();
        await GraphLocalEdgeMutationTests.SeedAsync(setup, cancellationToken);
        await using var host = database.CreateContext();
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var writer = host
            .Graph<GraphLocalEdgeMutationTests.LocalGraph>()
            .InGraph(7L)
            .Mutations();

        Exception? caught = null;

        // Act
        var failure = await Record.ExceptionAsync(() => writer.ExecuteAsync(
            async (children, callbackCancellationToken) =>
            {
                await children.AddEdgeAsync(1L, 2L, callbackCancellationToken);
                caught = await Record.ExceptionAsync(() => children.AddEdgeAsync(2L, 99L, callbackCancellationToken));
            },
            cancellationToken));

        var count = await host
            .Set<NativeEdge>()
            .CountAsync(cancellationToken);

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
    public async Task ExecuteAsync_Delta_UsesExactNetRelationAndRetainsNativeFilterProjection(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            GraphLocalEdgeMutationTests.Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var setup = database.CreateContext();
        await GraphLocalEdgeMutationTests.SeedAsync(setup, cancellationToken);
        await GraphLocalEdgeMutationTests.SeedOriginalAsync(setup, cancellationToken);
        await using var host = database.CreateContext();
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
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
                async (children, callbackCancellationToken) =>
                {
                    await children
                        .Edge(1L, 2L)
                        .RemoveAsync(callbackCancellationToken);

                    await children.AddEdgeAsync(1L, 2L, callbackCancellationToken);
                    await children.AddEdgeAsync(2L, 3L, callbackCancellationToken);
                },
                async (effects, callbackCancellationToken) =>
                {
                    added = await effects.Reachability!.Added.LongCountAsync(callbackCancellationToken);
                    removed = await effects.Reachability.Removed.LongCountAsync(callbackCancellationToken);
                    targets = await effects
                        .Reachability
                        .Added
                        .Where(change => change.Source.Key == 1L)
                        .Select(change => change.Target.Key)
                        .ToListAsync(callbackCancellationToken);
                },
                cancellationToken);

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
    public async Task ExecuteAsync_DeltaCurrentBeforeImage_ObeysActualNativeSnapshotProfile(
        string target,
        bool snapshot
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            GraphLocalEdgeMutationTests.Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var setup = database.CreateContext();
        await GraphLocalEdgeMutationTests.SeedAsync(setup, cancellationToken);
        await using var host = database.CreateContext();
        await host.Database.OpenConnectionAsync(cancellationToken);
        await MySqlTestSessionFacts.ApplySnapshotProfileAsync(host, snapshot, cancellationToken);
        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var oldCount = await host
            .Set<NativeEdge>()
            .CountAsync(cancellationToken);

        await GraphLocalEdgeMutationTests.SeedOriginalAsync(setup, cancellationToken);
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
                async (children, callbackCancellationToken) =>
                {
                    workStarted = true;
                    await children
                        .Edge(1L, 2L)
                        .RemoveAsync(callbackCancellationToken);
                },
                async (effects, callbackCancellationToken) =>
                    lost = await effects.Reachability!.Removed.ToListAsync(callbackCancellationToken),
                cancellationToken));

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
            Assert.Equal(GraphRollbackDisposition.HostAlreadyRolledBack, GraphFailures.Inspect(failure)!.Disposition);
        }
        else
        {
            Assert.Null(failure);
            Assert.True(workStarted);
            Assert.NotNull(lost);
            var lostPair = Assert.Single(lost);
            Assert.Equal(1L, lostPair.Source.Key);
            Assert.Equal(2L, lostPair.Target.Key);
        }
    }

    /// <summary>Quiesces an abandoned native effect reader before completing the outer boundary.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ExecuteAsync_AbandonedEffectReader_ClosesBeforeBoundaryCompletion(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            GraphLocalEdgeMutationTests.Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var setup = database.CreateContext();
        await GraphLocalEdgeMutationTests.SeedAsync(setup, cancellationToken);
        await using var host = database.CreateContext();
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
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
                async (children, callbackCancellationToken) =>
                {
                    await children.AddEdgeAsync(1L, 2L, callbackCancellationToken);
                    await children.AddEdgeAsync(2L, 3L, callbackCancellationToken);
                },
                async (effects, callbackCancellationToken) =>
                {
                    abandoned = effects.Reachability!
                        .Added
                        .ReadBatchesAsync(1, callbackCancellationToken)
                        .GetAsyncEnumerator(callbackCancellationToken);

                    first = await abandoned.MoveNextAsync();
                },
                cancellationToken);

        var stored = await host
            .Set<NativeEdge>()
            .CountAsync(cancellationToken);

        var expired = await Record.ExceptionAsync(async () => await abandoned!.MoveNextAsync());
        await abandoned!.DisposeAsync();

        // Assert
        Assert.True(first);
        Assert.Equal(2, stored);
        Assert.Equal(
            GraphErrorCode.LifetimeExpired,
            Assert.IsType<GraphException>(expired)
                .Code);

        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    /// <summary>Borrows the real EF child for unselected business fields and generated journal output.</summary>
    [Theory]
    [MemberData(nameof(BusinessCases))]
    public async Task ExecuteAsync_UnselectedBusiness_SaveInsideConsumeSharesAtomicBoundary(
        string target,
        bool selectedModel,
        bool fail
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            selectedModel
                ? ConfigureBusiness
                : ConfigureOrdinaryBusiness,
            accessRuleFilter: selectedModel,
            hostFilters: false,
            cancellationToken: cancellationToken);

        await using var setup = database.CreateContext();
        if (selectedModel)
        {
            await GraphLocalEdgeMutationTests.SeedProofAsync(setup, advance: true, cancellationToken);
        }
        else
        {
            await GraphLocalEdgeMutationTests.SeedAsync(setup, cancellationToken);
        }

        await using var host = database.CreateContext();
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var business = await host
            .Set<NativeNode>()
            .SingleAsync(row => row.Id == 3L, cancellationToken);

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
                async (children, callbackCancellationToken) =>
                    await children.AddEdgeAsync(1L, 2L, callbackCancellationToken),
                async (effects, callbackCancellationToken) =>
                {
                    direct = await effects.DirectEdges!.LongCountAsync(callbackCancellationToken);
                    business.Payload = "host-business";

                    // WHY: The awaited mutation or Host-save operation finishes its callback before this context is
                    // disposed.
                    // ReSharper disable once AccessToDisposedClosure
                    host.Add(journal);

                    // WHY: The awaited mutation or Host-save operation finishes its callback before this context is
                    // disposed.
                    // ReSharper disable once AccessToDisposedClosure
                    await host.SaveGraphHostChangesAsync(

                        // ReSharper disable once AccessToDisposedClosure
                        host.SaveChangesAsync,
                        callbackCancellationToken);

                    generated = journal.Id;
                    business.Payload = "host-business-final";

                    // WHY: The awaited mutation or Host-save operation finishes its callback before this context is
                    // disposed.
                    // ReSharper disable once AccessToDisposedClosure
                    await host.SaveGraphHostChangesAsync(

                        // ReSharper disable once AccessToDisposedClosure
                        host.SaveChangesAsync,
                        callbackCancellationToken);

                    if (fail)
                    {
                        throw original;
                    }
                },
                cancellationToken));

        var edges = await host
            .Set<NativeEdge>()
            .CountAsync(cancellationToken);

        var journals = await host
            .Set<GroupBusinessJournal>()
            .AsNoTracking()
            .CountAsync(cancellationToken);

        var stored = await host
            .Set<NativeNode>()
            .AsNoTracking()
            .Where(row => row.Id == 3L)
            .Select(row => row.Payload)
            .SingleAsync(cancellationToken);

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
    public async Task ExecuteAsync_EmptyHost_SavesInsideGroupPreserveNoopAndActualTransaction(
        string target,
        bool selectedModel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            selectedModel
                ? ConfigureBusiness
                : ConfigureOrdinaryBusiness,
            accessRuleFilter: selectedModel,
            hostFilters: false,
            cancellationToken: cancellationToken);

        await using var setup = database.CreateContext();

        if (selectedModel)
        {
            await GraphLocalEdgeMutationTests.SeedProofAsync(setup, advance: true, cancellationToken);
        }
        else
        {
            await GraphLocalEdgeMutationTests.SeedAsync(setup, cancellationToken);
        }

        await using var host = database.CreateContext();
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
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
            .CountAsync(cancellationToken);

        var first = -1;
        var second = -1;
        long direct = -1;

        // Act
        var receipt = await writer
            .WithDirectChanges()
            .ExecuteAsync(
                async (_, callbackCancellationToken) =>
                {
                    first = await host.SaveGraphHostChangesAsync(
                        host.SaveChangesAsync,
                        callbackCancellationToken);

                    second = await host.SaveGraphHostChangesAsync(
                        host.SaveChangesAsync,
                        callbackCancellationToken);
                },
                async (effects, callbackCancellationToken) =>
                    direct = await effects.DirectEdges!.LongCountAsync(callbackCancellationToken),
                cancellationToken);

        var nodes = await host
            .Set<NativeNode>()
            .CountAsync(cancellationToken);

        var edges = await host
            .Set<NativeEdge>()
            .CountAsync(cancellationToken);

        var journals = await host
            .Set<GroupBusinessJournal>()
            .CountAsync(cancellationToken);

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
    public async Task ExecuteAsync_DirectEffect_FiltersCountsAndProjectionUseNativeKeyDomains(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            NativeGraphDefinitions.ConfigureConverted,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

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

            await setup.SaveChangesAsync(cancellationToken);
        }

        await using var host = database.CreateContext();
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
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
                async (children, callbackCancellationToken) =>
                {
                    await children.AddEdgeAsync(source, destination, callbackCancellationToken);
                    await children
                        .Edge(source, destination)
                        .RemoveAsync(callbackCancellationToken);

                    await children.AddEdgeAsync(source, destination, callbackCancellationToken);
                },
                async (effects, callbackCancellationToken) =>
                {
                    var selected = effects.DirectEdges!.Where(change => change.Edge.Source == source
                        && change.Edge.Graph.Key == 7L);

                    count = await selected.LongCountAsync(callbackCancellationToken);
                    projected = await selected
                        .Where(change => change.Kind == GraphDirectEdgeChangeKind.Added)
                        .Select(change => change.Edge.Target)
                        .ToListAsync(callbackCancellationToken);

                    await using var reader = selected
                        .ReadBatchesAsync(1, callbackCancellationToken)
                        .GetAsyncEnumerator(callbackCancellationToken);

                    first = await reader.MoveNextAsync();
                },
                cancellationToken);

        var stored = await host
            .Set<NativeConvertedEdge>()
            .CountAsync(cancellationToken);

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

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class GroupBusinessJournal
    {
        public long Id { get; set; }
        public string Message { get; set; } = string.Empty;
    }
}
