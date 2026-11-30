namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Exercises real scoped current/range protection independently of the later original-edge writer.</summary>
public sealed class GraphPairGuardConcurrencyTests
{
    private const string FirstName = "r\u00e9sum\u00e9 ";
    private const string SecondName = "target";
    private static readonly string[] s_expectedStringGraphTenantStorageId = ["Graph", "Tenant", "StorageId"];
    private static readonly ulong[] s_expectedUlong1Ul2Ul3Ul = [1UL, 2UL, 3UL];

    private static readonly string[] s_expectedStringGraphTenantFromStorageId =
        ["Graph", "Tenant", "FromStorageId"];

    private static readonly GuardScopeKey s_scope = new(4, 1, 7);
    private static readonly string[] s_layoutNames = ["none", "native", "nodes", "originals", "both"];
    private static readonly Guid s_firstNode = new("11111111-1111-1111-1111-111111111111");
    private static readonly Guid s_secondNode = new("22222222-2222-2222-2222-222222222222");
    private static readonly Guid s_originalId = new("dddddddd-dddd-dddd-dddd-dddddddddddd");
    private readonly GraphDatabaseFixture _servers;

    public GraphPairGuardConcurrencyTests(
        GraphDatabaseFixture servers
    )
    {
        _servers = servers;
    }

    /// <summary>Separates the native reference route and all four actually selected adjacency layouts.</summary>
    public static TheoryData<string, string> Layouts
    {
        get
        {
            var cases = new TheoryData<string, string>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var layout in s_layoutNames)
                {
                    cases.Add(target.Alias, layout);
                }
            }

            return cases;
        }
    }

    /// <summary>Distinguishes native alias self identity from an ordinary two-endpoint edge.</summary>
    public static TheoryData<string, string, bool> Identities
    {
        get
        {
            var cases = new TheoryData<string, string, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var layout in s_layoutNames)
                {
                    cases.Add(target.Alias, layout, false);
                    cases.Add(target.Alias, layout, true);
                }
            }

            return cases;
        }
    }

    /// <summary>Separates simple/reversed pairs from independent multigraph owner identities.</summary>
    public static TheoryData<string, string, bool, bool> Absences
    {
        get
        {
            var cases = new TheoryData<string, string, bool, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var layout in s_layoutNames)
                {
                    foreach (var named in new[] { false, true })
                    {
                        cases.Add(target.Alias, layout, named, false);
                        cases.Add(target.Alias, layout, named, true);
                    }
                }
            }

            return cases;
        }
    }

    /// <summary>Separates inactive-retained document mismatch from incomplete retained coverage.</summary>
    public static TheoryData<string, string> InvalidRetained
    {
        get
        {
            var cases = new TheoryData<string, string>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                cases.Add(target.Alias, "document");
                cases.Add(target.Alias, "coverage");
            }

            return cases;
        }
    }

    /// <summary>
    /// Separates failures before command dispatch from faults after an actual successful header INSERT.
    /// </summary>
    public static TheoryData<string, bool> Dispatches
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

    /// <summary>Separates direct literal coordinates from real principal-join family binding.</summary>
    public static TheoryData<string, bool> EndpointFamilies => BooleanModes;

    /// <summary>
    /// Runs both explicitly named boolean modes of each consuming native control on selected servers.
    /// </summary>
    public static TheoryData<string, bool> BooleanModes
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

    /// <summary>
    /// Covers each real derived guard row, including both retained generations and pair orientations.
    /// </summary>
    public static TheoryData<string, string, bool, ulong, byte> DerivedGuards
    {
        get
        {
            var cases = new TheoryData<string, string, bool, ulong, byte>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var layout in s_layoutNames.Where(layout => layout is not "none"))
                {
                    foreach (var generation in new[] { 1UL, 2UL })
                    {
                        cases.Add(target.Alias, layout, false, generation, 0);
                        cases.Add(target.Alias, layout, false, generation, 1);
                        cases.Add(target.Alias, layout, true, generation, 0);
                    }
                }
            }

            return cases;
        }
    }

    /// <summary>Separates the actual named and simple removal overloads in every selected physical layout.</summary>
    public static TheoryData<string, string, bool> PresentRemovals
    {
        get
        {
            var cases = new TheoryData<string, string, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var layout in s_layoutNames)
                {
                    cases.Add(target.Alias, layout, false);
                    cases.Add(target.Alias, layout, true);
                }
            }

            return cases;
        }
    }

    /// <summary>Checks the absent self-pair address in each retained native layout generation.</summary>
    public static TheoryData<string, string, ulong> AbsentPairGenerations
    {
        get
        {
            var cases = new TheoryData<string, string, ulong>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var layout in s_layoutNames.Where(layout => layout is not "none"))
                {
                    cases.Add(target.Alias, layout, 1UL);
                    cases.Add(target.Alias, layout, 2UL);
                }
            }

            return cases;
        }
    }

    /// <summary>Isolates owner gaps from physical-original FK waits through real compact-original parents.</summary>
    public static TheoryData<string, string, ulong> AbsentOwnerGenerations
    {
        get
        {
            var cases = new TheoryData<string, string, ulong>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var layout in new[] { "originals", "both" })
                {
                    cases.Add(target.Alias, layout, 1UL);
                    cases.Add(target.Alias, layout, 2UL);
                }
            }

            return cases;
        }
    }

    /// <summary>Separates the four adjacency layouts from the deliberately coarser native reference barrier.</summary>
    public static TheoryData<string, string> AdjacencyLayouts
    {
        get
        {
            var cases = new TheoryData<string, string>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var layout in s_layoutNames.Where(layout => layout is not "none"))
                {
                    cases.Add(target.Alias, layout);
                }
            }

            return cases;
        }
    }

    [Theory]
    [MemberData(nameof(Identities))]
    public async Task Protect_CurrentWitnesses_PreserveLiteralsNativeAliasesAndConvertedPhysicalTuples(
        string target,
        string layout,
        bool self
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, layout, named: false, cancellationToken);
        await using var host = database.CreateContext();
        await OpenAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var operation = Operation(host, named: false, self);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 64 },
            cancellationToken);

        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            operation.Binding,
            execution,
            facts,
            cancellationToken);

        using var observation = database.Probe.Observe();

        // Act
        using var protection = await operation.Protect(frame, cancellationToken);
        var from = protection.From!;
        var actualName = from.Value(from.Source.Metadata.FindProperty(nameof(GuardNode.Name))!);
        var actualId = from.Value(from.Source.Metadata.FindProperty(nameof(GuardNode.StorageId))!);
        var arcs = protection.Arcs.Count;
        var retained = protection.GenerationState.Generations.ToArray();
        var compactNodes = protection.Descriptor.Adjacency?.Tables
                .Any(table => table.Role is GraphAdjacencyTableRole.CompactNode)
            ?? false;

        var compactOriginals = protection.Descriptor.Adjacency?.Tables
                .Any(table => table.Role is GraphAdjacencyTableRole.CompactOriginal)
            ?? false;

        var converter = from.Source.Metadata.FindProperty(nameof(GuardNode.StorageId))!
            .GetRelationalTypeMapping()
            .Converter;

        // WHY: Close the completed/compensated pair-guard frame before observing retained ownership, rollback
        // disposition and independent native rows.
        // ReSharper disable once DisposeOnUsingVariable
        protection.Dispose();
        await frame.CompleteAsync(cancellationToken);

        // WHY: Close the completed/compensated pair-guard frame before observing retained ownership, rollback
        // disposition and independent native rows.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();

        // Assert
        Assert.Equal(FirstName, actualName);
        Assert.Equal(s_firstNode, actualId);
        Assert.IsType<GuidToStringConverter>(converter);
        Assert.Equal(
            self
                ? 1
                : 2,
            arcs);

        Assert.Equal(
            layout is "none"
                ? []
                : [1UL, 2UL],
            retained);

        Assert.Equal(layout is "nodes" or "both", compactNodes);
        Assert.Equal(layout is "originals" or "both", compactOriginals);
        Assert.False(facts.EffectsMayHaveDispatched);
        Assert.True(facts.CompletionValidated);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostConstructions);
    }

    [Theory]
    [MemberData(nameof(Absences))]
    public async Task Protect_AnAbsentCrossSourceIdentity_BlocksNativeInsertionUntilTheHostEnds(
        string target,
        string layout,
        bool named,
        bool reverse
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, layout, named, cancellationToken);
        await using var host = database.CreateContext();
        await using var writer = database.CreateContext();
        await using var audit = Observer(database);
        await OpenAsync(host, cancellationToken);
        await writer.Database.OpenConnectionAsync(cancellationToken);
        await WriterReadBasisFixture.OpenOwnedSessionAsync(audit, WriterSnapshotProfile.Default, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        await using var writerTransaction = await writer.Database.BeginTransactionAsync(cancellationToken);
        var operation = Operation(host, named, self: false, reverse);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            operation.Binding,
            execution,
            facts,
            cancellationToken);

        var holder = ((MySqlConnection)host.Database.GetDbConnection()).ServerThread;
        var waiter = ((MySqlConnection)writer.Database.GetDbConnection()).ServerThread;
        Task<int>? pending = null;
        WriterLockWaitObservation? blocked = null;
        Exception? actFailure = null;
        var originals = -1;
        var affected = 0;
        using var watchdog = TestExecutionPolicy.CreateWatchdog(cancellationToken);

        // Act
        try
        {
            using (var protection = await operation.Protect(frame, cancellationToken))
            {
                originals = protection.Originals.Count;
            }

            await frame.CompleteAsync(cancellationToken);

            // WHY: Close the Graph frame but keep its Host transaction active before testing whether the independent
            // native writer remains correctly blocked.
            // ReSharper disable once DisposeOnUsingVariable
            await frame.DisposeAsync();
            pending = InsertOriginalAsync(
                writer,
                typeof(GuardOriginalB),
                s_originalId,
                reverse
                    ? SecondName
                    : FirstName,
                reverse
                    ? FirstName
                    : SecondName,
                "e" + (char)0x0301 + "dge ",
                enabled: true,
                watchdog.Token);

            blocked = await WriterReadBasisFixture.WaitForLockAsync(audit, pending, waiter, holder, watchdog.Token);
            await transaction.RollbackAsync(cancellationToken);
            affected = await pending;
            await writerTransaction.CommitAsync(cancellationToken);
        }
        catch (Exception unexpected)
        {
            actFailure = unexpected;
        }

        actFailure = await FinishWaitAsync(transaction, writerTransaction, pending, actFailure);
        GraphReadCleanup.Throw(actFailure);

        await using var observer = database.CreateContext();
        var actual = await CountAsync(observer, "GuardOriginalB", cancellationToken);

        // Assert
        Assert.Equal(0, originals);
        Assert.Equal(1, affected);
        var wait = Assert.IsType<WriterLockWaitObservation>(blocked);
        Assert.Equal(holder, wait.BlockingThreadId);
        Assert.Equal(waiter, wait.WaitingThreadId);
        Assert.Contains("GuardOriginalB", wait.Blocking.Table, StringComparison.Ordinal);
        Assert.Equal(3L, actual);
        Assert.True(facts.CompletionValidated);
        Assert.True(facts.GatesReleased);
        Assert.False(facts.EffectsMayHaveDispatched);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, audit.NativeOpenReaders);
    }

    [Theory]
    [MemberData(nameof(BooleanModes))]
    public async Task Protect_ANativeReferenceBarrier_ProtectsSourceAndGlobalFilterExcludedPhysicalRows(
        string target,
        bool sourceExcluded
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, "none", named: false, cancellationToken);
        await using (var seed = database.CreateContext())
        {
            seed.Add(
                new GuardOriginalA
                {
                    Graph = 7,
                    Tenant = 1,
                    StorageId = s_originalId,
                    Name = "hidden",
                    From = FirstName,
                    To = SecondName,
                    Enabled = !sourceExcluded,
                    Deleted = !sourceExcluded,
                    Payload = "before",
                });

            await seed.SaveChangesAsync(cancellationToken);
        }

        await using var host = database.CreateContext();
        await using var writer = database.CreateContext();
        await using var audit = Observer(database);
        await OpenAsync(host, cancellationToken);
        await writer.Database.OpenConnectionAsync(cancellationToken);
        await WriterReadBasisFixture.OpenOwnedSessionAsync(audit, WriterSnapshotProfile.Default, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        await using var writerTransaction = await writer.Database.BeginTransactionAsync(cancellationToken);
        var operation = Operation(host, named: false, self: false);
        var facts = new MySqlGraphMutationBoundary();
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            operation.Binding,
            execution,
            facts,
            cancellationToken);

        var holder = ((MySqlConnection)host.Database.GetDbConnection()).ServerThread;
        var waiter = ((MySqlConnection)writer.Database.GetDbConnection()).ServerThread;
        Task<int>? pending = null;
        WriterLockWaitObservation? blocked = null;
        Exception? actFailure = null;
        using var watchdog = TestExecutionPolicy.CreateWatchdog(cancellationToken);

        // Act
        try
        {
            using var protection = await operation.Protect(frame, cancellationToken);
            await frame.CompleteAsync(cancellationToken);

            // WHY: Close the Graph frame but keep its Host transaction active before testing whether the independent
            // native writer remains correctly blocked.
            // ReSharper disable once DisposeOnUsingVariable
            await frame.DisposeAsync();
            pending = writer
                .Set<GuardOriginalA>()
                .IgnoreQueryFilters()
                .Where(row => row.Graph == 7
                    && row.Tenant == 1
                    && row.StorageId == s_originalId)
                .ExecuteUpdateAsync(setters => setters.SetProperty(row => row.Payload, "after"), watchdog.Token);

            blocked = await WriterReadBasisFixture.WaitForLockAsync(audit, pending, waiter, holder, watchdog.Token);
            await transaction.RollbackAsync(cancellationToken);
            await pending;
            await writerTransaction.CommitAsync(cancellationToken);
        }
        catch (Exception unexpected)
        {
            actFailure = unexpected;
        }

        actFailure = await FinishWaitAsync(transaction, writerTransaction, pending, actFailure);
        GraphReadCleanup.Throw(actFailure);

        await using var observer = database.CreateContext();
        var payload = await observer
            .Set<GuardOriginalA>()
            .IgnoreQueryFilters()
            .Where(row => row.Graph == 7 && row.StorageId == s_originalId)
            .Select(row => row.Payload)
            .SingleAsync(cancellationToken);

        // Assert
        Assert.Contains(
            "GuardOriginalA",
            Assert.IsType<WriterLockWaitObservation>(blocked)
                .Blocking.Table,
            StringComparison.Ordinal);

        Assert.Equal("after", payload);
        Assert.False(facts.EffectsMayHaveDispatched);
        Assert.True(facts.CompletionValidated);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(InvalidRetained))]
    public async Task Protect_EveryRetainedGeneration_RequiresItsActualFullDocumentAndCompleteCoverage(
        string target,
        string corruption
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, "native", named: false, cancellationToken);
        await using var host = database.CreateContext();
        var descriptor = GraphModelMapping.Get(host.Model, typeof(GuardSimpleGraph));
        var generation = Table(host, descriptor, GraphAdjacencyTableRole.Generation);
        var shape = descriptor.StorageShape!;

        if (corruption is "document")
        {
            var document = Encoding.UTF8.GetBytes(shape.Document);
            document[0] ^= 1;
            var table = descriptor.Adjacency!.Tables.Single(role => role.Role is GraphAdjacencyTableRole.Generation);
            var mapping = host.Model.FindEntityType(table.EntityName)!.FindProperty("ShapeDocument")!
                .GetRelationalTypeMapping();

            await ExecuteSetupAsync(
                host,
                $$"""UPDATE {{generation}} SET `ShapeDocument` = @document WHERE `Generation` = 1""",
                [new MySqlGraphParameter("document", mapping, document, false)],
                cancellationToken);
        }
        else
        {
            await ExecuteSetupAsync(
                host,
                $$"""UPDATE {{generation}} SET `CoverageValidated` = 0 WHERE `Generation` = 1""",
                [],
                cancellationToken);
        }

        await OpenAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var operation = Operation(host, named: false, self: false);
        var facts = new MySqlGraphMutationBoundary();
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            operation.Binding,
            execution,
            facts,
            cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            using var unexpected = await operation.Protect(frame, cancellationToken);
        });

        await frame.CompensateAsync(failure!, cancellationToken);

        // WHY: Close the completed/compensated pair-guard frame before observing retained ownership, rollback
        // disposition and independent native rows.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();

        // Assert
        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(failure)
                .Reason);

        Assert.Same(failure, facts.PrimaryFailure);
        Assert.False(facts.EffectsMayHaveDispatched);
        Assert.True(facts.MarkerRolledBack);
        Assert.True(facts.FinalIdentityVerified);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task Protect_AnUninitializedLayout_CannotBePromotedToCoverageByALocalGuard(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(
            target,
            "native",
            named: false,
            cancellationToken,
            initialize: false);

        await using var host = database.CreateContext();
        await OpenAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var operation = Operation(host, named: false, self: false);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            operation.Binding,
            execution,
            facts,
            cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            using var unexpected = await operation.Protect(frame, cancellationToken);
        });

        await frame.CompensateAsync(failure!, cancellationToken);

        // WHY: Close the completed/compensated pair-guard frame before observing retained ownership, rollback
        // disposition and independent native rows.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();
        var headers = await CountRoleAsync(
            host,
            operation.Binding.Descriptor,
            GraphAdjacencyTableRole.Scope,
            cancellationToken);

        // Assert
        Assert.IsType<GraphMutationRejectedException>(failure);
        Assert.False(facts.EffectsMayHaveDispatched);
        Assert.Equal(0L, headers);
        Assert.True(facts.MarkerRolledBack);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task BootstrapAsync_Bootstrap_CreatesOnlyAnUnvalidatedOwnedTargetAndRollbackInvalidatesItsHandle(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(
            target,
            "native",
            named: false,
            cancellationToken,
            initialize: false);

        await using var host = database.CreateContext();
        await OpenAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        await host.Database.ExecuteSqlRawAsync(
            "UPDATE `GuardScopes` SET `Sentinel` = 11 WHERE `Graph` = 7",
            cancellationToken);

        var binding = host
            .Graph<GuardSimpleGraph>()
            .InGraph(s_scope)
            .Binding;

        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(binding, execution, facts, cancellationToken);
        var primary = new InvalidOperationException("The independent rebuild consumer rejected its population.");

        // Act
        using var protection =
            await MySqlGraphWriteProtection.BootstrapAsync(frame, binding, s_scope, cancellationToken);

        var targetGeneration = protection.GenerationState.TargetGeneration;
        var coverage = await ScalarAsync(
            host,
            $$"""
            SELECT `CoverageValidated` FROM {{
                Table(host, binding.Descriptor, GraphAdjacencyTableRole.Generation)
            }}
            """,
            cancellationToken);

        var active = protection.GenerationState.ActiveGeneration;
        await frame.CompensateAsync(primary, cancellationToken);
        var rollback = protection.ReconcileRollback();
        var stale = Record.Exception(protection.Validate);

        // WHY: Close the completed/compensated pair-guard frame before observing retained ownership, rollback
        // disposition and independent native rows.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();
        var headers = await CountRoleAsync(host, binding.Descriptor, GraphAdjacencyTableRole.Scope, cancellationToken);
        var generations = await CountRoleAsync(
            host,
            binding.Descriptor,
            GraphAdjacencyTableRole.Generation,
            cancellationToken);

        var sentinel = await ScalarAsync(
            host,
            "SELECT `Sentinel` FROM `GuardScopes` WHERE `Graph` = 7",
            cancellationToken);

        // Assert
        Assert.Equal(1UL, targetGeneration);
        Assert.Equal(0L, coverage);
        Assert.Null(active);
        Assert.True(facts.EffectsMayHaveDispatched);
        Assert.Same(primary, facts.PrimaryFailure);
        Assert.Equal(MySqlGraphProtectionRollback.BootstrapStateLost, rollback);
        Assert.IsType<InvalidOperationException>(stale);
        Assert.Equal(0L, headers);
        Assert.Equal(0L, generations);
        Assert.Equal(11L, sentinel);
        Assert.True(facts.MarkerRolledBack);
        Assert.True(facts.FinalIdentityVerified);
        Assert.Empty(facts.CleanupFailures);
        Assert.Null(GraphFailures.Inspect(primary));
    }

    [Theory]
    [MemberData(nameof(Dispatches))]
    public async Task BootstrapAsync_FailedBootstrap_KeepsPossibleDispatchOnTheOriginalBoundaryBeforeAnyHandleReturns(
        string target,
        bool afterDispatch
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(
            target,
            "native",
            named: false,
            cancellationToken,
            initialize: false);

        var fault = new HeaderInsertFault(afterDispatch);
        await using var host = database.CreateContext(interceptor: fault);
        await OpenAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var binding = host
            .Graph<GuardSimpleGraph>()
            .InGraph(s_scope)
            .Binding;

        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(binding, execution, facts, cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            using var unexpected = await MySqlGraphWriteProtection.BootstrapAsync(
                frame,
                binding,
                s_scope,
                cancellationToken);
        });

        await frame.CompensateAsync(failure!, cancellationToken);

        // WHY: Close the completed/compensated pair-guard frame before observing retained ownership, rollback
        // disposition and independent native rows.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();
        var headers = await CountRoleAsync(host, binding.Descriptor, GraphAdjacencyTableRole.Scope, cancellationToken);

        // Assert
        Assert.True(fault.Triggered);
        Assert.Same(fault.Failure, failure);
        Assert.Same(failure, facts.PrimaryFailure);
        Assert.True(facts.EffectsMayHaveDispatched);
        Assert.True(facts.MarkerRolledBack);
        Assert.True(facts.FinalIdentityVerified);
        Assert.Equal(0L, headers);
        Assert.Empty(facts.CleanupFailures);
        Assert.Null(GraphFailures.Inspect(failure!));
    }

    [Theory]
    [MemberData(nameof(Layouts))]
    public async Task Protect_PhysicalScopeIsolation_AllowsADistinctScopeToInsertWhileTheHostIsOpen(
        string target,
        string layout
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, layout, named: false, cancellationToken);
        await using var host = database.CreateContext();
        await using var writer = database.CreateContext();
        await using var audit = Observer(database);
        await OpenAsync(host, cancellationToken);
        await writer.Database.OpenConnectionAsync(cancellationToken);
        await WriterReadBasisFixture.OpenOwnedSessionAsync(audit, WriterSnapshotProfile.Default, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        await using var writerTransaction = await writer.Database.BeginTransactionAsync(cancellationToken);
        var operation = Operation(host, named: false, self: false);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            operation.Binding,
            execution,
            facts,
            cancellationToken);

        using var watchdog = TestExecutionPolicy.CreateWatchdog(cancellationToken);

        var holder = ((MySqlConnection)host.Database.GetDbConnection()).ServerThread;
        var waiter = ((MySqlConnection)writer.Database.GetDbConnection()).ServerThread;
        Task<int>? pending = null;
        int affected;
        bool holderStillActive;
        var commandStart = database.Probe.Commands.Count;

        // Act
        try
        {
            using var protection = await operation.Protect(frame, cancellationToken);
            pending = InsertOriginalAsync(
                writer,
                typeof(GuardOriginalB),
                s_originalId,
                FirstName,
                SecondName,
                "other-scope",
                enabled: true,
                watchdog.Token,
                graph: 8);

            // WHY: A native lock oracle distinguishes a cross-scope protection conflict from
            // an unexplained watchdog expiry without relaxing the required foreign progress.
            while (!pending.IsCompleted)
            {
                var blocked = await WriterReadBasisFixture.ReadLockWaitAsync(audit, waiter, holder, watchdog.Token);

                if (blocked is not null)
                {
                    var reads = database
                        .Probe
                        .Commands
                        .Skip(commandStart)
                        .Where(command =>
                            command.Kind == "reader"
                            && command.Sql.Contains("`GuardOriginalB`", StringComparison.Ordinal)
                            && (command.Sql.Contains("FOR UPDATE", StringComparison.Ordinal)
                                || command.Sql.Contains("LOCK IN SHARE MODE", StringComparison.Ordinal)))
                        .ToArray();

                    throw new InvalidOperationException(
                        "Distinct-scope insertion was blocked by the Host: "
                        + JsonSerializer.Serialize(
                            new
                            {
                                Wait = blocked,
                                Reads = reads,
                            }));
                }
            }

            affected = await pending;
            await writerTransaction.CommitAsync(cancellationToken);
            holderStillActive = await MySqlTestSessionFacts.ReadTransactionActiveAsync(host, cancellationToken);
            await frame.CompleteAsync(cancellationToken);

            // WHY: Close the completed/compensated pair-guard frame before observing retained ownership, rollback
            // disposition and independent native rows.
            // ReSharper disable once DisposeOnUsingVariable
            await frame.DisposeAsync();
        }
        catch (Exception primary)
        {
            var failure = primary;

            try
            {
                await frame.CompensateAsync(primary, CancellationToken.None);

                // WHY: Close the completed/compensated pair-guard frame before observing retained ownership, rollback
                // disposition and independent native rows.
                // ReSharper disable once DisposeOnUsingVariable
                await frame.DisposeAsync();
            }
            catch (Exception cleanup)
            {
                failure = GraphReadCleanup.Combine(failure, cleanup);
            }

            var completedFailure = await FinishWaitAsync(transaction, writerTransaction, pending, failure);
            GraphReadCleanup.Throw(completedFailure);

            throw;
        }

        // Assert
        Assert.Equal(1, affected);
        Assert.True(holderStillActive);
        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.False(facts.EffectsMayHaveDispatched);
        Assert.True(facts.CompletionValidated);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task Protect_ANamedOwner_IsResolvedAcrossAllCurrentPhysicalSourcesWithNativeAliasEquality(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, "none", named: true, cancellationToken);
        await using (var seed = database.CreateContext())
        {
            seed.Add(
                new GuardOriginalB
                {
                    Graph = 7,
                    Tenant = 1,
                    StorageId = s_originalId,
                    Name = "e" + (char)0x0301 + "dge ",
                    From = SecondName,
                    To = FirstName,
                    Enabled = true,
                    Payload = "actual-owner",
                });

            await seed.SaveChangesAsync(cancellationToken);
        }

        await using var host = database.CreateContext();
        await OpenAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var operation = Operation(host, named: true, self: false);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            operation.Binding,
            execution,
            facts,
            cancellationToken);

        // Act
        using var protection = await operation.Protect(frame, cancellationToken);
        var original = protection.Originals.Single();
        var source = original.Source.Metadata.ClrType;
        var locator = original.Value(original.Source.Metadata.FindProperty(nameof(GuardOriginalB.StorageId))!);
        var storedFrom = original.Value(original.Source.Metadata.FindProperty(nameof(GuardOriginalB.From))!);
        var storedTo = original.Value(original.Source.Metadata.FindProperty(nameof(GuardOriginalB.To))!);
        var storedName = original.Value(original.Source.Metadata.FindProperty(nameof(GuardOriginalB.Name))!);
        var physicalOrder = original.Source.Metadata.FindPrimaryKey()!
            .Properties
            .Select(property => property.Name)
            .ToArray();

        await frame.CompleteAsync(cancellationToken);

        // WHY: Close the completed/compensated pair-guard frame before observing retained ownership, rollback
        // disposition and independent native rows.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();

        // Assert
        Assert.Equal(typeof(GuardOriginalB), source);
        Assert.Equal(s_originalId, locator);
        Assert.Equal(SecondName, storedFrom);
        Assert.Equal(FirstName, storedTo);
        Assert.Equal("e" + (char)0x0301 + "dge ", storedName);
        Assert.Equal(s_expectedStringGraphTenantStorageId, physicalOrder);
        Assert.False(facts.EffectsMayHaveDispatched);
        Assert.True(facts.CompletionValidated);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task Protect_TwoPhysicalSources_CannotPartitionOneNativeLogicalOwnerByTheirSourceSlots(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, "none", named: true, cancellationToken);
        await using (var seed = database.CreateContext())
        {
            seed.Add(
                new GuardOriginalA
                {
                    Graph = 7,
                    Tenant = 1,
                    StorageId = s_originalId,
                    Name = "EDGE",
                    From = FirstName,
                    To = SecondName,
                    Enabled = true,
                });

            seed.Add(
                new GuardOriginalB
                {
                    Graph = 7,
                    Tenant = 1,
                    StorageId = s_originalId,
                    Name = "e" + (char)0x0301 + "dge ",
                    From = SecondName,
                    To = FirstName,
                    Enabled = true,
                });

            await seed.SaveChangesAsync(cancellationToken);
        }

        await using var host = database.CreateContext();
        await OpenAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var operation = Operation(host, named: true, self: false);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            operation.Binding,
            execution,
            facts,
            cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            using var unexpected = await operation.Protect(frame, cancellationToken);
        });

        await frame.CompensateAsync(failure!, cancellationToken);

        // WHY: Close the completed/compensated pair-guard frame before observing retained ownership, rollback
        // disposition and independent native rows.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();

        // Assert
        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(failure)
                .Reason);

        Assert.Same(failure, facts.PrimaryFailure);
        Assert.False(facts.EffectsMayHaveDispatched);
        Assert.True(facts.MarkerRolledBack);
        Assert.True(facts.FinalIdentityVerified);
        Assert.Empty(facts.CleanupFailures);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task LocalAsync_AFixedInstanceWithoutPhysicalScope_ProtectsAnEntireEmptyOriginalTable(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(
            target,
            "none",
            named: false,
            cancellationToken,
            fixedInstance: true);

        await using var host = database.CreateContext();
        await using var writer = database.CreateContext();
        await using var audit = Observer(database);
        await OpenAsync(host, cancellationToken);
        await writer.Database.OpenConnectionAsync(cancellationToken);
        await WriterReadBasisFixture.OpenOwnedSessionAsync(audit, WriterSnapshotProfile.Default, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        await using var writerTransaction = await writer.Database.BeginTransactionAsync(cancellationToken);
        var binding = host
            .Graph<GuardFixedGraph>()
            .InGraph(11L)
            .Mutations()
            .Binding;

        var from = new GuardNodeKey(7, "RESUME");
        var to = new GuardNodeKey(7, SecondName);
        var request = new GraphEdgeAddRequest<long, GuardNodeKey, SimpleEdgeKey<GuardNodeKey>>(
            binding,
            new SimpleEdgeKey<GuardNodeKey>(from, to, EdgeKind.Undirected),
            new EdgeInput<GuardNodeKey>(from, to),
            default);

        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding.HostBinding,
            execution,
            facts,
            cancellationToken);

        Task<int>? pending = null;
        WriterLockWaitObservation? blocked = null;
        Exception? actFailure = null;
        using var watchdog = TestExecutionPolicy.CreateWatchdog(cancellationToken);

        // Act
        try
        {
            using var protection = await MySqlGraphWriteProtection.LocalAsync(frame, request, cancellationToken);
            await frame.CompleteAsync(cancellationToken);

            // WHY: Close the Graph frame but keep its Host transaction active before testing whether the independent
            // native writer remains correctly blocked.
            // ReSharper disable once DisposeOnUsingVariable
            await frame.DisposeAsync();
            pending = InsertOriginalAsync(
                writer,
                typeof(GuardOriginalA),
                s_originalId,
                FirstName,
                SecondName,
                "fixed-insert",
                enabled: true,
                watchdog.Token,
                graph: 8);

            blocked = await WriterReadBasisFixture.WaitForLockAsync(
                audit,
                pending,
                ((MySqlConnection)writer.Database.GetDbConnection()).ServerThread,
                ((MySqlConnection)host.Database.GetDbConnection()).ServerThread,
                watchdog.Token);

            await transaction.RollbackAsync(cancellationToken);
            await pending;
            await writerTransaction.CommitAsync(cancellationToken);
        }
        catch (Exception unexpected)
        {
            actFailure = unexpected;
        }

        actFailure = await FinishWaitAsync(transaction, writerTransaction, pending, actFailure);
        GraphReadCleanup.Throw(actFailure);

        var installed = await ScalarAsync(
            host,
            """
            SELECT COUNT(*) FROM information_schema.TABLES
            WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME LIKE 'GuardAdj_%'
            """,
            cancellationToken);

        // Assert
        Assert.Contains(
            "GuardOriginalA",
            Assert.IsType<WriterLockWaitObservation>(blocked)
                .Blocking.Table,
            StringComparison.Ordinal);

        Assert.Null(binding.Descriptor.Adjacency);
        Assert.Equal(0L, installed);
        Assert.True(facts.CompletionValidated);
        Assert.False(facts.EffectsMayHaveDispatched);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task LocalAsync_AForeignDefinitionInTheSameContext_CannotBorrowAnotherFramesProtection(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, "none", named: false, cancellationToken);
        await using var host = database.CreateContext();
        await OpenAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var original = Operation(host, named: false, self: false);
        var foreign = host
            .Graph<GuardOtherGraph>()
            .InGraph(s_scope)
            .Mutations()
            .Binding;

        var from = new GuardNodeKey(7, "RESUME");
        var to = new GuardNodeKey(7, SecondName);
        var request = new GraphEdgeAddRequest<GuardScopeKey, GuardNodeKey, SimpleEdgeKey<GuardNodeKey>>(
            foreign,
            new SimpleEdgeKey<GuardNodeKey>(from, to, EdgeKind.Undirected),
            new EdgeInput<GuardNodeKey>(from, to),
            default);

        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            original.Binding,
            execution,
            facts,
            cancellationToken);

        using var observation = database.Probe.Observe();

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            using var unexpected = await MySqlGraphWriteProtection.LocalAsync(frame, request, cancellationToken);
        });

        var protectionCommands = database.Probe.Commands.Count;
        await frame.CompensateAsync(failure!, cancellationToken);

        // WHY: Close the completed/compensated pair-guard frame before observing retained ownership, rollback
        // disposition and independent native rows.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.InvalidRequest,
            Assert.IsType<GraphQueryException>(failure)
                .Reason);

        Assert.Equal(0, protectionCommands);
        Assert.False(facts.EffectsMayHaveDispatched);
        Assert.False(facts.MarkerCreated);
        Assert.False(facts.MarkerRolledBack);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task Protect_ReadCommittedRecordLocks_AreNotReportedAsAbsenceProtection(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, "none", named: false, cancellationToken);
        await using var host = database.CreateContext();
        await OpenAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.ReadCommitted,
            cancellationToken);

        var operation = Operation(host, named: false, self: false);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            operation.Binding,
            execution,
            facts,
            cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            using var unexpected = await operation.Protect(frame, cancellationToken);
        });

        await frame.CompensateAsync(failure!, cancellationToken);

        // WHY: Close the completed/compensated pair-guard frame before observing retained ownership, rollback
        // disposition and independent native rows.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.UnsupportedCombination,
            Assert.IsType<GraphQueryException>(failure)
                .Reason);

        Assert.Equal(
            IsolationLevel.ReadCommitted,
            transaction.GetDbTransaction()
                .IsolationLevel);

        Assert.False(facts.EffectsMayHaveDispatched);
        Assert.False(facts.MarkerCreated);
        Assert.False(facts.MarkerRolledBack);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task Protect_AnIndependentlyChangingRule_RequiresItsRealHostProofBeforeSourceOrEffectIo(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, "none", named: false, cancellationToken, nested: true);
        await using var host = database.CreateContext();
        await OpenAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var operation = Operation(host, named: false, self: false);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            operation.Binding,
            execution,
            facts,
            cancellationToken);

        using var observation = database.Probe.Observe();

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            using var unexpected = await operation.Protect(frame, cancellationToken);
        });

        // WHY: Snapshot before compensation adds marker/session cleanup commands. The only
        // admitted call-time command is the actual session-state probe, which reads no Host source.
        var commandsBeforeCompensation = database.Probe.Commands;
        var healthSql = GraphNativeTransactionOracle.HealthSql(frame.Lease);

        var sourceOrEffectCommands = commandsBeforeCompensation
            .Where(command =>
                command.Sql != healthSql)
            .ToArray();

        await frame.CompensateAsync(failure!, cancellationToken);

        // WHY: Close the completed/compensated pair-guard frame before observing retained ownership, rollback
        // disposition and independent native rows.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.UnsupportedCombination,
            Assert.IsType<GraphQueryException>(failure)
                .Reason);

        Assert.NotEmpty(commandsBeforeCompensation);
        Assert.Empty(sourceOrEffectCommands);
        Assert.False(facts.EffectsMayHaveDispatched);
        Assert.False(facts.MarkerCreated);
        Assert.False(facts.MarkerRolledBack);
        Assert.Empty(facts.CleanupFailures);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task BootstrapAsync_Bootstrap_AllocatesAfterEveryRetainedGenerationWithoutActivatingOrClaimingCoverage(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, "native", named: false, cancellationToken);
        await using var host = database.CreateContext();
        await OpenAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var binding = host
            .Graph<GuardSimpleGraph>()
            .InGraph(s_scope)
            .Binding;

        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(binding, execution, facts, cancellationToken);

        // Act
        using var protection =
            await MySqlGraphWriteProtection.BootstrapAsync(frame, binding, s_scope, cancellationToken);

        var next = await ScalarAsync(
            host,
            $$"""SELECT `NextGeneration` FROM {{Table(host, binding.Descriptor, GraphAdjacencyTableRole.Scope)}}""",
            cancellationToken);

        var coverage = await ScalarAsync(
            host,
            $$"""
            SELECT `CoverageValidated` FROM {{
                Table(host, binding.Descriptor, GraphAdjacencyTableRole.Generation)
            }} WHERE `Generation` = 3
            """,
            cancellationToken);

        var generations = protection.GenerationState.Generations.ToArray();
        var active = protection.GenerationState.ActiveGeneration;
        var targetGeneration = protection.GenerationState.TargetGeneration;
        await frame.CompleteAsync(cancellationToken);

        // WHY: Close the completed/compensated pair-guard frame before observing retained ownership, rollback
        // disposition and independent native rows.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();

        // Assert
        Assert.Equal(s_expectedUlong1Ul2Ul3Ul, generations);
        Assert.Equal(2UL, active);
        Assert.Equal(3UL, targetGeneration);
        Assert.Equal(4L, next);
        Assert.Equal(0L, coverage);
        Assert.True(facts.EffectsMayHaveDispatched);
        Assert.True(facts.CompletionValidated);
    }

    [Theory]
    [MemberData(nameof(Layouts))]
    public async Task Protect_JoinedEndpoints_UseTheCompleteProtectedConvertedPrincipalTuple(
        string target,
        string layout
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, layout, named: false, cancellationToken, joined: true);
        await using var host = database.CreateContext();
        await OpenAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var operation = Operation(host, named: false, self: false);
        var source = operation.Binding.Descriptor.Sources.First(candidate => candidate.Kind is GraphSourceKind.Edge);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            operation.Binding,
            execution,
            facts,
            cancellationToken);

        using var observation = database.Probe.Observe();

        // Act
        using var protection = await operation.Protect(frame, cancellationToken);
        var tuple = source.SourceKey!
            .DependentForeignKey
            .Select(property => property.Name)
            .ToArray();

        var nativeTuple = source
            .SourceKey
            .PrincipalKey
            .Select(property => protection.From!.Value(property.Metadata))
            .ToArray();

        var originalCommands = database
            .Probe
            .Commands
            .Where(command => command.Sql.Contains(
                "GuardOriginal",
                StringComparison.Ordinal))
            .ToArray();

        await frame.CompleteAsync(cancellationToken);

        // WHY: Close the completed/compensated pair-guard frame before observing retained ownership, rollback
        // disposition and independent native rows.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();

        // Assert
        Assert.Equal(GraphEndpointBindingKind.PrincipalJoin, source.SourceKey.BindingKind);
        Assert.Equal(s_expectedStringGraphTenantFromStorageId, tuple);
        Assert.Equal([7L, 1L, s_firstNode], nativeTuple);
        Assert.Contains(
            originalCommands,
            command => command.Sql.Contains("FromStorageId", StringComparison.Ordinal)
                && command.Sql.Contains("ToStorageId", StringComparison.Ordinal));

        Assert.Contains(
            originalCommands.SelectMany(command => command.Parameters),
            parameter =>
                Equals(parameter.Value, s_firstNode.ToString("D", CultureInfo.InvariantCulture)));

        Assert.False(facts.EffectsMayHaveDispatched);
        Assert.True(facts.CompletionValidated);
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task BootstrapAsync_ARolledBackUnpublishedTargetNumber_RequiresFreshAuthorityEvenWhenReissued(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(
            target,
            "native",
            named: false,
            cancellationToken,
            initialize: false);

        await using var host = database.CreateContext();
        await OpenAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var binding = host
            .Graph<GuardSimpleGraph>()
            .InGraph(s_scope)
            .Binding;

        var firstExecution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var firstFacts = new MySqlGraphMutationBoundary();
        await using var firstFrame = await MySqlGraphMutationScope.OpenAsync(
            binding,
            firstExecution,
            firstFacts,
            cancellationToken);

        var primary = new InvalidOperationException("The first unactivated target was rejected.");

        // Act
        using var oldProtection = await MySqlGraphWriteProtection.BootstrapAsync(
            firstFrame,
            binding,
            s_scope,
            cancellationToken);

        var discarded = oldProtection.GenerationState.TargetGeneration;
        await firstFrame.CompensateAsync(primary, cancellationToken);
        var rollback = oldProtection.ReconcileRollback();

        // WHY: Close the rolled-back or first frame before testing fresh-generation authority or the independent
        // second owner.
        // ReSharper disable once DisposeOnUsingVariable
        await firstFrame.DisposeAsync();
        Exception? stale;
        int staleCommands;

        using (database.Probe.Observe())
        {
            stale = Record.Exception(oldProtection.BeforeEffect);
            staleCommands = database.Probe.Commands.Count;
        }

        var secondFacts = new MySqlGraphMutationBoundary();
        var secondExecution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        await using var secondFrame = await MySqlGraphMutationScope.OpenAsync(
            binding,
            secondExecution,
            secondFacts,
            cancellationToken);

        using var fresh = await MySqlGraphWriteProtection.BootstrapAsync(
            secondFrame,
            binding,
            s_scope,
            cancellationToken);

        fresh.RequireOperation(binding);
        var reissued = fresh.GenerationState.TargetGeneration;
        var active = fresh.GenerationState.ActiveGeneration;
        var coverage = await ScalarAsync(
            host,
            $$"""
            SELECT `CoverageValidated` FROM {{
                Table(host, binding.Descriptor, GraphAdjacencyTableRole.Generation)
            }}
            """,
            cancellationToken);

        await secondFrame.CompleteAsync(cancellationToken);

        // WHY: Close the completed/compensated pair-guard frame before observing retained ownership, rollback
        // disposition and independent native rows.
        // ReSharper disable once DisposeOnUsingVariable
        await secondFrame.DisposeAsync();

        // Assert
        Assert.Equal(1UL, discarded);
        Assert.Equal(discarded, reissued);
        Assert.NotSame(firstFrame, secondFrame);
        Assert.NotSame(firstFacts, secondFacts);
        Assert.NotEqual(firstFrame.MarkerName, secondFrame.MarkerName);
        Assert.Equal(MySqlGraphProtectionRollback.BootstrapStateLost, rollback);
        Assert.IsType<InvalidOperationException>(stale);
        Assert.Equal(0, staleCommands);
        Assert.Null(active);
        Assert.Equal(0L, coverage);
        Assert.Same(primary, firstFacts.PrimaryFailure);
        Assert.True(firstFacts.EffectsMayHaveDispatched);
        Assert.True(secondFacts.EffectsMayHaveDispatched);
        Assert.True(secondFacts.CompletionValidated);
        Assert.False(firstFacts.CompletionValidated);
        Assert.Null(GraphFailures.Inspect(primary));
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task Protect_LocalRollback_KeepsNativeAbsenceLocksAndTheHostSentinelUntilExplicitAbort(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, "none", named: false, cancellationToken);
        await using var host = database.CreateContext();
        await using var writer = database.CreateContext();
        await using var audit = Observer(database);
        await OpenAsync(host, cancellationToken);
        await writer.Database.OpenConnectionAsync(cancellationToken);
        await WriterReadBasisFixture.OpenOwnedSessionAsync(audit, WriterSnapshotProfile.Default, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        await using var writerTransaction = await writer.Database.BeginTransactionAsync(cancellationToken);
        await host.Database.ExecuteSqlRawAsync(
            "UPDATE `GuardScopes` SET `Sentinel` = 11 WHERE `Graph` = 7",
            cancellationToken);

        var operation = Operation(host, named: false, self: false);
        var facts = new MySqlGraphMutationBoundary();
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            operation.Binding,
            execution,
            facts,
            cancellationToken);

        var metadata = host.Model.FindEntityType(typeof(GuardOriginalA))!;
        var idMapping = metadata.FindProperty(nameof(GuardOriginalA.StorageId))!.GetRelationalTypeMapping();
        var textMapping = metadata.FindProperty(nameof(GuardOriginalA.Name))!.GetRelationalTypeMapping();
        var primary = new InvalidOperationException("The consumer failed after its real original INSERT.");
        Task<int>? pending = null;
        WriterLockWaitObservation? blocked = null;
        Exception? actFailure = null;
        var rolledBackCount = -1L;
        var beforeAbortSentinel = -1L;
        var reconciliation = MySqlGraphProtectionRollback.Unverified;
        using var watchdog = TestExecutionPolicy.CreateWatchdog(cancellationToken);

        // Act
        try
        {
            using var protection = await operation.Protect(frame, cancellationToken);
            protection.BeforeEffect();
            await MySqlGraphCommand.ExecuteAsync(
                frame.Lease,
                execution,
                """
                INSERT INTO `GuardOriginalA` (`Graph`,`Tenant`,`StorageId`,`Name`,`From`,`To`,`Enabled`,
                `Deleted`,`Payload`) VALUES (7,1,@id,'attempt',@from,@to,1,0,'graph-attempt')
                """,
                [
                    new MySqlGraphParameter("id", idMapping, s_originalId, false),
                    new MySqlGraphParameter("from", textMapping, FirstName, false),
                    new MySqlGraphParameter("to", textMapping, SecondName, false),
                ],
                cancellationToken);

            await frame.CompensateAsync(primary, cancellationToken);
            reconciliation = protection.ReconcileRollback();

            // WHY: Close the Graph frame but keep its Host transaction active before testing whether the independent
            // native writer remains correctly blocked.
            // ReSharper disable once DisposeOnUsingVariable
            await frame.DisposeAsync();
            rolledBackCount = await CountAsync(host, "GuardOriginalA", cancellationToken);
            beforeAbortSentinel = await ScalarAsync(
                host,
                "SELECT `Sentinel` FROM `GuardScopes` WHERE `Graph` = 7",
                cancellationToken);

            pending = InsertOriginalAsync(
                writer,
                typeof(GuardOriginalA),
                s_originalId,
                FirstName,
                SecondName,
                "after-abort",
                enabled: true,
                watchdog.Token);

            blocked = await WriterReadBasisFixture.WaitForLockAsync(
                audit,
                pending,
                ((MySqlConnection)writer.Database.GetDbConnection()).ServerThread,
                ((MySqlConnection)host.Database.GetDbConnection()).ServerThread,
                watchdog.Token);

            await transaction.RollbackAsync(cancellationToken);
            await pending;
            await writerTransaction.CommitAsync(cancellationToken);
        }
        catch (Exception unexpected)
        {
            actFailure = unexpected;
        }

        actFailure = await FinishWaitAsync(transaction, writerTransaction, pending, actFailure);
        GraphReadCleanup.Throw(actFailure);

        await using var observer = database.CreateContext();
        var remaining = await CountAsync(observer, "GuardOriginalA", cancellationToken);
        var finalSentinel = await ScalarAsync(
            observer,
            "SELECT `Sentinel` FROM `GuardScopes` WHERE `Graph` = 7",
            cancellationToken);

        // Assert
        Assert.Equal(MySqlGraphProtectionRollback.NativeLocksRetained, reconciliation);
        Assert.Equal(0L, rolledBackCount);
        Assert.Equal(11L, beforeAbortSentinel);
        Assert.Equal(1L, finalSentinel);
        Assert.Equal(1L, remaining);
        Assert.Contains(
            "GuardOriginalA",
            Assert.IsType<WriterLockWaitObservation>(blocked)
                .Blocking.Table,
            StringComparison.Ordinal);

        Assert.True(facts.EffectsMayHaveDispatched);
        Assert.Same(primary, facts.PrimaryFailure);
        Assert.True(facts.MarkerRolledBack);
        Assert.True(facts.MarkerReleased);
        Assert.True(facts.FinalIdentityVerified);
        Assert.Empty(facts.CleanupFailures);
        Assert.Null(GraphFailures.Inspect(primary));
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task Protect_AnEstablishedOldReadView_DoesNotReplaceTheProtectedCurrentOwner(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, "none", named: true, cancellationToken);
        await using (var seed = database.CreateContext())
        {
            seed.Add(
                new GuardOriginalB
                {
                    Graph = 7,
                    Tenant = 1,
                    StorageId = s_originalId,
                    Name = "e" + (char)0x0301 + "dge ",
                    From = FirstName,
                    To = SecondName,
                    Enabled = false,
                    Payload = "old",
                });

            await seed.SaveChangesAsync(cancellationToken);
        }

        await using var host = database.CreateContext();
        await OpenAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var old = await host
            .Set<GuardOriginalB>()
            .Where(row => row.Graph == 7 && row.Enabled)
            .Select(row => row.Name)
            .ToArrayAsync(cancellationToken);

        await using (var writer = database.CreateContext())
        {
            await writer
                .Set<GuardOriginalB>()
                .Where(row => row.Graph == 7 && row.StorageId == s_originalId)
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(row => row.Enabled, true)
                        .SetProperty(row => row.Payload, "current"),
                    cancellationToken);
        }

        var operation = Operation(host, named: true, self: false);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            operation.Binding,
            execution,
            facts,
            cancellationToken);

        // Act
        using var protection = await operation.Protect(frame, cancellationToken);
        var owner = protection.Originals.Single();
        var currentPayload = owner.Value(owner.Source.Metadata.FindProperty(nameof(GuardOriginalB.Payload))!);
        var stillOld = await host
            .Set<GuardOriginalB>()
            .Where(row => row.Graph == 7 && row.Enabled)
            .Select(row => row.Name)
            .ToArrayAsync(cancellationToken);

        await frame.CompleteAsync(cancellationToken);

        // WHY: Close the completed/compensated pair-guard frame before observing retained ownership, rollback
        // disposition and independent native rows.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();

        // Assert
        Assert.Empty(old);
        Assert.Empty(stillOld);
        Assert.Equal("current", currentPayload);
        Assert.Equal(typeof(GuardOriginalB), owner.Source.Metadata.ClrType);
        Assert.False(facts.EffectsMayHaveDispatched);
        Assert.True(facts.CompletionValidated);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task LocalAsync_AnAbsentNamed_RemoveKeepsItsCurrentGraphPreconditionWithoutInventingNodeOperands(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, "none", named: true, cancellationToken);
        await using var host = database.CreateContext();
        await host
            .Set<GuardNode>()
            .Where(row => row.Graph == 7)
            .ExecuteDeleteAsync(cancellationToken);

        await OpenAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var binding = host
            .Graph<GuardNamedGraph>()
            .InGraph(s_scope)
            .Mutations()
            .Binding;

        var request = new GraphEdgeRemoveRequest<GuardScopeKey, GuardNodeKey, GuardEdgeKey>(
            binding,
            new GuardEdgeKey(9, "EDGE"),
            default);

        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding.HostBinding,
            execution,
            facts,
            cancellationToken);

        // Act
        using var protection = await MySqlGraphWriteProtection.LocalAsync(frame, request, cancellationToken);
        var originals = protection.Originals.Count;
        var from = protection.From;
        var to = protection.To;
        await frame.CompleteAsync(cancellationToken);

        // WHY: Close the completed/compensated pair-guard frame before observing retained ownership, rollback
        // disposition and independent native rows.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();

        // Assert
        Assert.Equal(0, originals);
        Assert.Null(from);
        Assert.Null(to);
        Assert.False(facts.EffectsMayHaveDispatched);
        Assert.True(facts.CompletionValidated);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task LocalAsync_AnAbsentNamed_RemoveDoesNotHideAMissingRequiredGraphInstance(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, "none", named: true, cancellationToken);
        await using var host = database.CreateContext();
        await host
            .Set<GuardScope>()
            .Where(row => row.Graph == 7)
            .ExecuteDeleteAsync(cancellationToken);

        await OpenAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var binding = host
            .Graph<GuardNamedGraph>()
            .InGraph(s_scope)
            .Mutations()
            .Binding;

        var request = new GraphEdgeRemoveRequest<GuardScopeKey, GuardNodeKey, GuardEdgeKey>(
            binding,
            new GuardEdgeKey(9, "EDGE"),
            default);

        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding.HostBinding,
            execution,
            facts,
            cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            using var unexpected = await MySqlGraphWriteProtection.LocalAsync(frame, request, cancellationToken);
        });

        await frame.CompensateAsync(failure!, cancellationToken);

        // WHY: Close the completed/compensated pair-guard frame before observing retained ownership, rollback
        // disposition and independent native rows.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();

        // Assert
        Assert.Equal(
            GraphReferenceRole.Graph,
            Assert.IsType<GraphReferenceException>(failure)
                .Role);

        Assert.Same(failure, facts.PrimaryFailure);
        Assert.False(facts.EffectsMayHaveDispatched);
        Assert.True(facts.MarkerRolledBack);
    }

    [Theory]
    [MemberData(nameof(EndpointFamilies))]
    public async Task Protect_CoincidentNativeIdentifiers_DoNotAdmitAnOriginalFromAnotherEndpointFamily(
        string target,
        bool joined
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(
            target,
            "none",
            named: false,
            cancellationToken,
            joined: joined,
            family: "disjoint");

        await using (var seed = database.CreateContext())
        {
            seed.Add(
                new GuardOriginalA
                {
                    Graph = 7,
                    Tenant = 1,
                    StorageId = s_originalId,
                    Name = "other-family",
                    From = FirstName,
                    To = SecondName,
                    FromStorageId = s_firstNode,
                    ToStorageId = s_secondNode,
                    Enabled = true,
                });

            await seed.SaveChangesAsync(cancellationToken);
        }

        await using var host = database.CreateContext();
        await OpenAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var operation = Operation(host, named: false, self: false);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            operation.Binding,
            execution,
            facts,
            cancellationToken);

        // Act
        using var protection = await operation.Protect(frame, cancellationToken);
        var originals = protection.Originals.Count;
        var sourceKind = protection.From!
            .Root
            .Components(protection.From.Source.Key!, protection.From.Values)[0];

        await frame.CompleteAsync(cancellationToken);

        // WHY: Close the completed/compensated pair-guard frame before observing retained ownership, rollback
        // disposition and independent native rows.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();
        var otherFamily = await CountAsync(host, "GuardOriginalA", cancellationToken);

        // Assert
        Assert.Equal((byte)7, sourceKind);
        Assert.Equal(0, originals);
        Assert.Equal(1L, otherFamily);
        Assert.False(facts.EffectsMayHaveDispatched);
        Assert.True(facts.CompletionValidated);
        Assert.Empty(facts.CleanupFailures);
    }

    [Theory]
    [MemberData(nameof(EndpointFamilies))]
    public async Task LocalAsync_ReverseSpelling_StillResolvesAnUndirectedOriginalWithAsymmetricEndpointFamilies(
        string target,
        bool joined
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(
            target,
            "none",
            named: false,
            cancellationToken,
            joined: joined,
            family: "cross");

        await using (var seed = database.CreateContext())
        {
            seed.Add(
                new GuardOriginalA
                {
                    Graph = 7,
                    Tenant = 1,
                    StorageId = s_originalId,
                    Name = "cross-family",
                    From = FirstName,
                    To = SecondName,
                    FromStorageId = s_firstNode,
                    ToStorageId = s_secondNode,
                    Enabled = true,
                });

            await seed.SaveChangesAsync(cancellationToken);
        }

        await using var host = database.CreateContext();
        await OpenAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var binding = host
            .Graph<GuardSimpleGraph>()
            .InGraph(s_scope)
            .Mutations()
            .Binding;

        var from = new GuardNodeKey(7, SecondName);
        var to = new GuardNodeKey(8, "RESUME");
        var request = new GraphEdgeAddRequest<GuardScopeKey, GuardNodeKey, SimpleEdgeKey<GuardNodeKey>>(
            binding,
            new SimpleEdgeKey<GuardNodeKey>(from, to, EdgeKind.Undirected),
            new EdgeInput<GuardNodeKey>(from, to),
            default);

        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding.HostBinding,
            execution,
            facts,
            cancellationToken);

        // Act
        using var protection = await MySqlGraphWriteProtection.LocalAsync(frame, request, cancellationToken);
        var original = protection.Originals.Single();
        var storedFrom = original.Value(original.Source.Metadata.FindProperty(nameof(GuardOriginalA.From))!);
        var storedTo = original.Value(original.Source.Metadata.FindProperty(nameof(GuardOriginalA.To))!);
        var arcs = protection.Arcs.Count;
        await frame.CompleteAsync(cancellationToken);

        // WHY: Close the completed/compensated pair-guard frame before observing retained ownership, rollback
        // disposition and independent native rows.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();

        // Assert
        Assert.Equal(typeof(GuardOriginalA), original.Source.Metadata.ClrType);
        Assert.Equal(FirstName, storedFrom);
        Assert.Equal(SecondName, storedTo);
        Assert.Equal(2, arcs);
        Assert.False(facts.EffectsMayHaveDispatched);
        Assert.True(facts.CompletionValidated);
        Assert.Empty(facts.CleanupFailures);
    }

    [Theory]
    [MemberData(nameof(PresentRemovals))]
    public async Task Protect_PresentRemoval_ResolvesTheActualOriginalLocatorAndStoredOrientation(
        string target,
        string layout,
        bool named
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, layout, named, cancellationToken, present: true);
        await using var host = database.CreateContext();
        await OpenAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var operation = Removal(host, named);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            operation.Binding,
            execution,
            facts,
            cancellationToken);

        // Act
        using var protection = await operation.Protect(frame, cancellationToken);
        var original = protection.Originals.Single();
        var storedId = original.Value(original.Source.Metadata.FindProperty(nameof(GuardOriginalB.StorageId))!);
        var storedGraph = original.Value(original.Source.Metadata.FindProperty(nameof(GuardOriginalB.Graph))!);
        var storedTenant = original.Value(original.Source.Metadata.FindProperty(nameof(GuardOriginalB.Tenant))!);
        var storedLogicalName = original.Value(original.Source.Metadata.FindProperty(nameof(GuardOriginalB.Name))!);
        var storedFrom = original.Value(original.Source.Metadata.FindProperty(nameof(GuardOriginalB.From))!);
        var storedTo = original.Value(original.Source.Metadata.FindProperty(nameof(GuardOriginalB.To))!);
        var nodeCount = host
            .ChangeTracker
            .Entries<GuardNode>()
            .Count();

        var protectedFrom = protection.From is not null;
        var protectedTo = protection.To is not null;
        var generations = protection.GenerationState.Generations.ToArray();
        await frame.CompleteAsync(cancellationToken);

        // WHY: Close the completed/compensated pair-guard frame before observing retained ownership, rollback
        // disposition and independent native rows.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();

        // Assert
        Assert.Equal(typeof(GuardOriginalB), original.Source.Metadata.ClrType);
        Assert.Equal(s_originalId, storedId);
        Assert.Equal(7L, storedGraph);
        Assert.Equal(1L, storedTenant);
        Assert.Equal("e" + (char)0x0301 + "dge ", storedLogicalName);
        Assert.Equal(GraphKind.Undirected, operation.Binding.Descriptor.Kind);
        Assert.Equal(SecondName, storedFrom);
        Assert.Equal(FirstName, storedTo);
        Assert.Equal(!named, protectedFrom);
        Assert.Equal(!named, protectedTo);
        Assert.Equal(
            layout is "none"
                ? []
                : [1UL, 2UL],
            generations);

        Assert.Equal(0, nodeCount);
        Assert.False(facts.EffectsMayHaveDispatched);
        Assert.True(facts.CompletionValidated);
        Assert.Empty(facts.CleanupFailures);
    }

    [Theory]
    [MemberData(nameof(DerivedGuards))]
    public async Task Protect_EveryRetainedPairOrOwnerRow_IsLockedIndependentlyOfTheOriginalTable(
        string target,
        string layout,
        bool named,
        ulong generation,
        byte orientation
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, layout, named, cancellationToken, present: true);
        await using var host = database.CreateContext();
        await using var writer = database.CreateContext();
        await using var audit = Observer(database);
        await OpenAsync(host, cancellationToken);
        await writer.Database.OpenConnectionAsync(cancellationToken);
        await WriterReadBasisFixture.OpenOwnedSessionAsync(audit, WriterSnapshotProfile.Default, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        await using var writerTransaction = await writer.Database.BeginTransactionAsync(cancellationToken);
        var operation = Operation(host, named, self: false);
        var descriptor = operation.Binding.Descriptor;
        var role = named
            ? GraphAdjacencyTableRole.MultiOwner
            : GraphAdjacencyTableRole.SimpleArc;

        var table = descriptor.Adjacency!.Tables.Single(table => table.Role == role);
        var column = named
            ? "Kind"
            : "Orientation";

        var metadata = writer.Model.FindEntityType(table.EntityName)!;
        var root = writer
            .Set<Dictionary<string, object>>(table.EntityName)
            .AsNoTracking()
            .Where(row => EF.Property<ulong>(row, "Generation") == generation);

        if (!named)
        {
            root = root.Where(row => EF.Property<byte>(row, "Orientation") == orientation);
        }

        var selected = await root.SingleAsync(cancellationToken);
        var store = StoreObjectIdentifier.Table(table.TableName, table.Schema);
        var helper = writer.GetService<ISqlGenerationHelper>();
        List<MySqlGraphParameter> parameters = [];
        List<string> predicates = [];

        var keyProperties = metadata.FindPrimaryKey()!.Properties;

        // WHY: Build native key predicates in the declared primary-key tuple order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var propertyIndex = 0; propertyIndex < keyProperties.Count; propertyIndex++)
        {
            var property = keyProperties[propertyIndex];
            var name = "key" + parameters.Count.ToString(CultureInfo.InvariantCulture);
            parameters.Add(
                new MySqlGraphParameter(
                    name,
                    property.GetRelationalTypeMapping(),
                    selected[property.Name],
                    false));

            predicates.Add($$"""{{helper.DelimitIdentifier(property.GetColumnName(store)!)}} = @{{name}}""");
        }

        var sql = $$"""
            UPDATE {{Table(writer, descriptor, role)}} FORCE INDEX (`PRIMARY`) SET `{{column}}` = `{{column}}`
            WHERE {{string.Join(" AND ", predicates)}}
            """;

        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            operation.Binding,
            execution,
            facts,
            cancellationToken);

        var holder = ((MySqlConnection)host.Database.GetDbConnection()).ServerThread;
        var waiter = ((MySqlConnection)writer.Database.GetDbConnection()).ServerThread;
        Task<int>? pending = null;
        WriterLockWaitObservation? blocked = null;
        var affected = -1;
        Exception? failure = null;
        using var watchdog = TestExecutionPolicy.CreateWatchdog(cancellationToken);

        // Act
        try
        {
            using var protection = await operation.Protect(frame, cancellationToken);
            await frame.CompleteAsync(cancellationToken);

            // WHY: Close the Graph frame but keep its Host transaction active before testing whether the independent
            // native writer remains correctly blocked.
            // ReSharper disable once DisposeOnUsingVariable
            await frame.DisposeAsync();

            // WHY: An unchanged ordinary non-FK value still needs the derived row's exclusive
            // native lock. It cannot block on a parent-original FK check or an original-table DML.
            pending = ExecuteSetupAsync(writer, sql, parameters, watchdog.Token);
            blocked = await WriterReadBasisFixture.WaitForLockAsync(audit, pending, waiter, holder, watchdog.Token);
            await transaction.RollbackAsync(cancellationToken);
            affected = await pending;
            await writerTransaction.RollbackAsync(cancellationToken);
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = await FinishWaitAsync(transaction, writerTransaction, pending, failure);
        GraphReadCleanup.Throw(failure);
        await using var observer = database.CreateContext();
        var owners = await CountRoleAsync(observer, descriptor, role, cancellationToken);

        // Assert
        var wait = Assert.IsType<WriterLockWaitObservation>(blocked);
        Assert.Equal(holder, wait.BlockingThreadId);
        Assert.Equal(waiter, wait.WaitingThreadId);
        Assert.Contains(table.TableName, wait.Blocking.Table, StringComparison.Ordinal);
        Assert.Equal("PRIMARY", wait.Blocking.Index);
        Assert.Contains(table.TableName, wait.Requested.Table, StringComparison.Ordinal);
        Assert.Equal(1, affected);
        Assert.Equal(
            named
                ? 2L
                : 4L,
            owners);

        Assert.False(facts.EffectsMayHaveDispatched);
        Assert.True(facts.CompletionValidated);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, audit.NativeOpenReaders);
    }

    [Theory]
    [MemberData(nameof(BooleanModes))]
    public async Task Protect_AZeroIsolatedCompactNode_IsRejectedBeforeLocalDerivedWork(
        string target,
        bool compactOriginals
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(
            target,
            compactOriginals
                ? "both"
                : "nodes",
            named: false,
            cancellationToken);

        await using var host = database.CreateContext();
        await OpenAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var operation = Operation(host, named: false, self: false);
        var table = operation.Binding.Descriptor.Adjacency!.Tables
            .Single(table => table.Role is GraphAdjacencyTableRole.CompactNode);

        var metadata = host.Model.FindEntityType(table.EntityName)!;
        var nodeKey = operation.Binding.Descriptor.Sources.Single(source => source.Kind is GraphSourceKind.HostNode)
            .Key!;

        var name = "N"
            + nodeKey
                .Components
                .Single(component => component.Path[^1] is nameof(GuardNodeKey.Name))
                .Index
                .ToString(CultureInfo.InvariantCulture);

        var selected = await host
            .Set<Dictionary<string, object>>(table.EntityName)
            .AsNoTracking()
            .SingleAsync(
                row => EF.Property<ulong>(row, "Generation") == 1UL
                    && EF.Property<string>(row, name) == FirstName,
                cancellationToken);

        var old = (ulong)selected["Node"];
        await ExecuteSetupAsync(
            host,
            $$"""
            UPDATE {{
                Table(
                    host,
                    operation.Binding.Descriptor,
                    GraphAdjacencyTableRole.CompactNode)
            }} SET `Node` = 0 WHERE `Node` = @old
            """,
            [new MySqlGraphParameter("old", metadata.FindProperty("Node")!.GetRelationalTypeMapping(), old, false)],
            cancellationToken);

        var actualZero = await ScalarAsync(
            host,
            $$"""
            SELECT COUNT(*) FROM {{
                Table(host, operation.Binding.Descriptor, GraphAdjacencyTableRole.CompactNode)
            }} WHERE `Generation` = 1 AND `Node` = 0
            """,
            cancellationToken);

        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            operation.Binding,
            execution,
            facts,
            cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            using var unexpected = await operation.Protect(frame, cancellationToken);
        });

        await frame.CompensateAsync(failure!, cancellationToken);

        // WHY: Close the completed/compensated pair-guard frame before observing retained ownership, rollback
        // disposition and independent native rows.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();

        // Assert
        Assert.Equal(1L, actualZero);
        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(failure)
                .Reason);

        Assert.Contains("positive", failure.Message, StringComparison.Ordinal);
        Assert.False(facts.EffectsMayHaveDispatched);
        Assert.Same(failure, facts.PrimaryFailure);
        Assert.True(facts.MarkerRolledBack);
        Assert.Empty(facts.CleanupFailures);
    }

    [Fact]
    public void
        GraphPairGuardConcurrency_ANavigationEndpoint_CannotSelectOneOfTwoSameMetadataNodePopulationsImplicitly()
    {
        // Arrange
        var guard = new GuardOfflineConnection();
        var options = new DbContextOptionsBuilder<NativeContext>()
            .UseMySql(
                "Server=127.0.0.1;Database=GuardAliasOffline;UserID=offline;",
                MySqlServerVersion.MariaDb(new Version(12, 3, 3)),
                native => native.UseGraphs())
            .ReplaceService<IModelCacheKeyFactory, NativeModelCacheKeyFactory>()
            .AddInterceptors(guard)
            .Options;

        using var context = new NativeContext(options)
        {
            Configuration = model => Configure(
                model,
                "none",
                named: false,
                fixedInstance: false,
                nested: false,
                joined: true,
                family: "same",
                ambiguousNode: true),
            EngineVersion = new Version(12, 3, 3),
        };

        // Act
        // WHY: Record.Exception invokes this check synchronously before the captured resource is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var failure = Record.Exception(() => _ = context.Model);

        // Assert
        Assert.Equal(
            GraphMappingFailureReason.EndpointIdentityMismatch,
            Assert.IsType<GraphMappingException>(failure)
                .Reason);

        Assert.Contains("one declared node population", failure.Message, StringComparison.Ordinal);

        // WHY: The interceptor independently records native opening attempts. Resolving Database
        // services here would initialize the intentionally rejected model a second time outside Act.
        Assert.Equal(0, guard.OpeningAttempts);
    }

    [Theory]
    [MemberData(nameof(BooleanModes))]
    public async Task InsertPhysicalRowAsync_AnExistingZeroCompactParent_CannotBypassTheOrdinaryArcReferenceCheck(
        string target,
        bool named
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, "both", named, cancellationToken, present: true);
        await using var host = database.CreateContext();
        await OpenAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var operation = Operation(host, named, self: false);
        var descriptor = operation.Binding.Descriptor;
        var nodeTable = descriptor.Adjacency!.Tables.Single(table => table.Role is GraphAdjacencyTableRole.CompactNode);
        var arcRole = named
            ? GraphAdjacencyTableRole.MultiArc
            : GraphAdjacencyTableRole.SimpleArc;

        var arcTable = descriptor.Adjacency.Tables.Single(table => table.Role == arcRole);
        var zeroNode = await host
            .Set<Dictionary<string, object>>(nodeTable.EntityName)
            .AsNoTracking()
            .FirstAsync(row => EF.Property<ulong>(row, "Generation") == 1UL, cancellationToken);

        var candidate = await host
            .Set<Dictionary<string, object>>(arcTable.EntityName)
            .AsNoTracking()
            .SingleAsync(
                row => EF.Property<ulong>(row, "Generation") == 1UL
                    && EF.Property<byte>(row, "Orientation") == 0,
                cancellationToken);

        var third = new Guid("33333333-3333-3333-3333-333333333333");
        const string thirdName = "zero-isolate";
        await NativeDatabase.InsertMappedFixtureRowAsync(
            host,
            new GuardNode
            {
                Graph = 7,
                Tenant = 1,
                StorageId = third,
                Name = thirdName,
                Enabled = true,
            },
            cancellationToken);

        var canonical = descriptor.Sources.Single(source => source.Kind is GraphSourceKind.HostNode)
            .Key!;

        var namePart = canonical.Components.Single(component => component.Path[^1] is nameof(GuardNodeKey.Name));
        zeroNode["Node"] = 0UL;
        zeroNode["N" + namePart.Index.ToString(CultureInfo.InvariantCulture)] = thirdName;
        var witness = descriptor.Adjacency.Endpoints.Single(endpoint =>
            endpoint.Side is GraphAdjacencyEndpointSide.Node);

        for (var index = 0; index < witness.PrincipalTuple.Count; index++)
        {
            if (witness.PrincipalTuple[index].Name is nameof(GuardNode.StorageId))
            {
                zeroNode[witness.WitnessTuple[index].Name] = third;
            }
            else if (witness.PrincipalTuple[index].Name is nameof(GuardNode.Name))
            {
                zeroNode[witness.WitnessTuple[index].Name] = thirdName;
            }
        }

        candidate["FromNode"] = 0UL;
        var design = host
            .GetService<IDesignTimeModel>()
            .Model
            .FindEntityType(arcTable.EntityName)!;

        var expectedCheck = Assert.IsType<string>(
            design
                .GetCheckConstraints()
                .Single(check =>
                    check.Sql.Contains("`FromNode` > 0", StringComparison.Ordinal))
                .Name);

        var mode = await StringScalarAsync(host, "SELECT @@SESSION.sql_mode", cancellationToken);
        var stringMapping = host
            .GetService<IRelationalTypeMappingSource>()
            .FindMapping(typeof(string))!;

        var changedMode = IncludeNoAutoValueOnZero(mode);

        Exception? failure = null;
        Exception? rejected = null;
        var zeroCount = -1L;
        var arcCount = -1L;

        try
        {
            await ExecuteSetupAsync(
                host,
                "SET SESSION sql_mode = @mode",
                [new MySqlGraphParameter("mode", stringMapping, changedMode, false)],
                cancellationToken);

            // WHY: Explicit zero is legal native corruption under this owned test mode. Its
            // real scoped endpoint witness removes a missing-parent FK as an alternative oracle.
            await InsertPhysicalRowAsync(host, nodeTable, zeroNode, cancellationToken);
            zeroCount = await ScalarAsync(
                host,
                $$"""
                SELECT COUNT(*) FROM {{
                    Table(host, descriptor, GraphAdjacencyTableRole.CompactNode)
                }} WHERE `Generation` = 1 AND `Node` = 0
                """,
                cancellationToken);

            // Act
            rejected = await Record.ExceptionAsync(() =>
                InsertPhysicalRowAsync(host, arcTable, candidate, cancellationToken));

            arcCount = await CountRoleAsync(host, descriptor, arcRole, cancellationToken);
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        try
        {
            await ExecuteSetupAsync(
                host,
                "SET SESSION sql_mode = @mode",
                [new MySqlGraphParameter("mode", stringMapping, mode, false)],
                CancellationToken.None);
        }
        catch (Exception cleanup)
        {
            failure = GraphReadCleanup.Combine(failure, cleanup);
        }

        GraphReadCleanup.Throw(failure);
        var restored = await StringScalarAsync(host, "SELECT @@SESSION.sql_mode", cancellationToken);

        // Assert
        Assert.Equal(1L, zeroCount);
        var native = Assert.IsType<MySqlException>(rejected);
        Assert.Equal(
            MySqlTestSessionFacts.IsMariaDb(host)
                ? 4025
                : 3819,
            native.Number);

        Assert.Contains(expectedCheck, native.Message, StringComparison.Ordinal);
        Assert.Equal(4L, arcCount);
        Assert.Equal(mode, restored);
    }

    [Theory]
    [MemberData(nameof(BooleanModes))]
    public async Task InsertPhysicalRowAsync_AnExistingZeroOriginalParent_CannotBypassItsOrdinaryReferenceCheck(
        string target,
        bool named
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, "both", named, cancellationToken, present: true);
        await using var host = database.CreateContext();
        await OpenAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var operation = Operation(host, named, self: false);
        var descriptor = operation.Binding.Descriptor;
        var adjacency = descriptor.Adjacency!;
        var map = adjacency.Tables.Single(table => table.Role is GraphAdjacencyTableRole.CompactOriginal);
        var role = named
            ? GraphAdjacencyTableRole.MultiOwner
            : GraphAdjacencyTableRole.SimpleArc;

        var consumer = adjacency.Tables.Single(table => table.Role == role);
        var zeroOriginal = await host
            .Set<Dictionary<string, object>>(map.EntityName)
            .AsNoTracking()
            .SingleAsync(row => EF.Property<ulong>(row, "Generation") == 1UL, cancellationToken);

        var root = host
            .Set<Dictionary<string, object>>(consumer.EntityName)
            .AsNoTracking()
            .Where(row => EF.Property<ulong>(row, "Generation") == 1UL);

        if (!named)
        {
            root = root.Where(row => EF.Property<byte>(row, "Orientation") == 0);
        }

        var candidate = await root.SingleAsync(cancellationToken);
        var physical = new Guid("eeeeeeee-eeee-eeee-eeee-eeeeeeeeeeee");
        const string logical = "zero-original";
        await NativeDatabase.InsertMappedFixtureRowAsync(
            host,
            new GuardOriginalB
            {
                Graph = 7,
                Tenant = 1,
                StorageId = physical,
                Name = logical,
                From = FirstName,
                To = FirstName,
                FromStorageId = s_firstNode,
                ToStorageId = s_firstNode,
                Enabled = true,
            },
            cancellationToken);

        var original = adjacency.Originals.Single(original => original.SourcePaths.Contains(
            descriptor.Sources.Single(source => source.Metadata.ClrType == typeof(GuardOriginalB))
                .Path));

        zeroOriginal["Original"] = 0UL;

        for (var index = 0; index < original.ScopedPrincipalTuple.Count; index++)
        {
            if (original.ScopedPrincipalTuple[index].Name is nameof(GuardOriginalB.StorageId))
            {
                zeroOriginal[original.WitnessTuple[index].Name] = physical;
            }
            else if (original.ScopedPrincipalTuple[index].Name is nameof(GuardOriginalB.Name))
            {
                zeroOriginal[original.WitnessTuple[index].Name] = logical;
            }
        }

        candidate["Original"] = 0UL;

        if (named)
        {
            var key = descriptor.Sources.First(source => source.Kind is GraphSourceKind.Edge)
                .Key!;

            var part = key.Components.Single(component => component.Path[^1] is nameof(GuardEdgeKey.Name));
            var name = "L" + part.Index.ToString(CultureInfo.InvariantCulture);
            zeroOriginal[name] = logical;
            candidate[name] = logical;
        }
        else
        {
            // WHY: The new self pair has a distinct simple primary address and real endpoint parents.
            // Its rejected insert cannot be explained by the existing nonself pair's unique constraint.
            candidate["FromNode"] = candidate["ToNode"];
        }

        var design = host
            .GetService<IDesignTimeModel>()
            .Model
            .FindEntityType(consumer.EntityName)!;

        var expectedCheck = Assert.IsType<string>(
            design
                .GetCheckConstraints()
                .Single(check =>
                    check.Sql.Contains("`Original` > 0", StringComparison.Ordinal))
                .Name);

        var mode = await StringScalarAsync(host, "SELECT @@SESSION.sql_mode", cancellationToken);
        var stringMapping = host
            .GetService<IRelationalTypeMappingSource>()
            .FindMapping(typeof(string))!;

        var changedMode = IncludeNoAutoValueOnZero(mode);

        Exception? failure = null;
        Exception? rejected = null;
        var zeroCount = -1L;

        try
        {
            await ExecuteSetupAsync(
                host,
                "SET SESSION sql_mode = @mode",
                [new MySqlGraphParameter("mode", stringMapping, changedMode, false)],
                cancellationToken);

            await InsertPhysicalRowAsync(host, map, zeroOriginal, cancellationToken);
            zeroCount = await ScalarAsync(
                host,
                $$"""
                SELECT COUNT(*) FROM {{
                    Table(host, descriptor, GraphAdjacencyTableRole.CompactOriginal)
                }} WHERE `Generation` = 1 AND `Original` = 0
                """,
                cancellationToken);

            // Act
            rejected = await Record.ExceptionAsync(() =>
                InsertPhysicalRowAsync(host, consumer, candidate, cancellationToken));
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        try
        {
            await ExecuteSetupAsync(
                host,
                "SET SESSION sql_mode = @mode",
                [new MySqlGraphParameter("mode", stringMapping, mode, false)],
                CancellationToken.None);
        }
        catch (Exception cleanup)
        {
            failure = GraphReadCleanup.Combine(failure, cleanup);
        }

        GraphReadCleanup.Throw(failure);
        var restored = await StringScalarAsync(host, "SELECT @@SESSION.sql_mode", cancellationToken);

        // Assert
        Assert.Equal(1L, zeroCount);
        var native = Assert.IsType<MySqlException>(rejected);
        Assert.Equal(
            MySqlTestSessionFacts.IsMariaDb(host)
                ? 4025
                : 3819,
            native.Number);

        Assert.Contains(expectedCheck, native.Message, StringComparison.Ordinal);
        Assert.Equal(mode, restored);
    }

    [Theory]
    [MemberData(nameof(AbsentPairGenerations))]
    public async Task Protect_AnAbsentPair_HasItsOwnNativePrimaryGapEvenWithRealFkParents(
        string target,
        string layout,
        ulong generation
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, layout, named: false, cancellationToken, present: true);
        await using var host = database.CreateContext();
        await using var writer = database.CreateContext();
        await using var audit = Observer(database);
        await OpenAsync(host, cancellationToken);
        await writer.Database.OpenConnectionAsync(cancellationToken);
        await WriterReadBasisFixture.OpenOwnedSessionAsync(audit, WriterSnapshotProfile.Default, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        await using var writerTransaction = await writer.Database.BeginTransactionAsync(cancellationToken);
        var operation = Operation(host, named: false, self: true);
        var descriptor = operation.Binding.Descriptor;
        var adjacency = descriptor.Adjacency!;
        var table = adjacency.Tables.Single(table => table.Role is GraphAdjacencyTableRole.SimpleArc);
        var candidate = await writer
            .Set<Dictionary<string, object>>(table.EntityName)
            .AsNoTracking()
            .SingleAsync(
                row => EF.Property<ulong>(row, "Generation") == generation
                    && EF.Property<byte>(row, "Orientation") == 0,
                cancellationToken);

        if (candidate.ContainsKey("FromNode"))
        {
            candidate["FromNode"] = candidate["ToNode"];
        }
        else
        {
            var key = descriptor.Sources.Single(source => source.Kind is GraphSourceKind.HostNode)
                .Key!;

            var indexedComponents = key.Components;

            // WHY: Copy endpoint coordinates in the declared canonical component order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var componentIndex = 0; componentIndex < indexedComponents.Count; componentIndex++)
            {
                var component = indexedComponents[componentIndex];
                var suffix = component.Index.ToString(CultureInfo.InvariantCulture);
                candidate["F" + suffix] = candidate["T" + suffix];
            }

            var toWitness = adjacency.Endpoints.Single(endpoint => endpoint.Side is GraphAdjacencyEndpointSide.To);
            var fromWitness = adjacency.Endpoints.Single(endpoint => endpoint.Side is GraphAdjacencyEndpointSide.From);

            for (var index = 0; index < fromWitness.PrincipalTuple.Count; index++)
            {
                var source = toWitness
                    .PrincipalTuple
                    .Select((property, position) => (property, position))
                    .Single(pair => pair.property.Metadata == fromWitness.PrincipalTuple[index].Metadata)
                    .position;

                candidate[fromWitness.WitnessTuple[index].Name] = candidate[toWitness.WitnessTuple[source].Name];
            }
        }

        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            operation.Binding,
            execution,
            facts,
            cancellationToken);

        var holder = ((MySqlConnection)host.Database.GetDbConnection()).ServerThread;
        var waiter = ((MySqlConnection)writer.Database.GetDbConnection()).ServerThread;
        Task<int>? pending = null;
        WriterLockWaitObservation? blocked = null;
        var affected = -1;
        var originals = -1;
        Exception? failure = null;
        using var watchdog = TestExecutionPolicy.CreateWatchdog(cancellationToken);

        // Act
        try
        {
            using var protection = await operation.Protect(frame, cancellationToken);
            originals = protection.Originals.Count;
            await frame.CompleteAsync(cancellationToken);

            // WHY: Close the Graph frame but keep its Host transaction active before testing whether the independent
            // native writer remains correctly blocked.
            // ReSharper disable once DisposeOnUsingVariable
            await frame.DisposeAsync();

            // WHY: This is hostile derived DML, not a legitimate Graph original insertion. Every
            // original/endpoint/generation parent is real, so the exact arc gap is independently observable.
            pending = InsertPhysicalRowAsync(writer, table, candidate, watchdog.Token);
            blocked = await WriterReadBasisFixture.WaitForLockAsync(audit, pending, waiter, holder, watchdog.Token);
            await transaction.RollbackAsync(cancellationToken);
            affected = await pending;
            await writerTransaction.RollbackAsync(cancellationToken);
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = await FinishWaitAsync(transaction, writerTransaction, pending, failure);
        GraphReadCleanup.Throw(failure);
        await using var observer = database.CreateContext();
        var arcs = await CountRoleAsync(observer, descriptor, GraphAdjacencyTableRole.SimpleArc, cancellationToken);

        // Assert
        Assert.Equal(0, originals);
        Assert.Equal(1, affected);
        var wait = Assert.IsType<WriterLockWaitObservation>(blocked);
        Assert.Contains(table.TableName, wait.Blocking.Table, StringComparison.Ordinal);
        Assert.Equal("PRIMARY", wait.Blocking.Index);
        Assert.Equal("RECORD", wait.Blocking.Type);
        Assert.Contains(table.TableName, wait.Requested.Table, StringComparison.Ordinal);
        Assert.Equal(4L, arcs);
        Assert.False(facts.EffectsMayHaveDispatched);
        Assert.True(facts.CompletionValidated);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, audit.NativeOpenReaders);
    }

    [Theory]
    [MemberData(nameof(AbsentOwnerGenerations))]
    public async Task Protect_AnAbsentOwnerGap_IsIndependentOfItsRealCompactParentAndOriginalLocks(
        string target,
        string layout,
        ulong generation
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, layout, named: true, cancellationToken);
        await using var host = database.CreateContext();
        await using var writer = database.CreateContext();
        await using var audit = Observer(database);
        var operation = Operation(host, named: true, self: false);
        var descriptor = operation.Binding.Descriptor;
        var adjacency = descriptor.Adjacency!;
        var table = adjacency.Tables.Single(table => table.Role is GraphAdjacencyTableRole.MultiOwner);
        var map = adjacency
            .Tables
            .Single(adjacencyTable => adjacencyTable.Role is GraphAdjacencyTableRole.CompactOriginal);

        var source = descriptor.Sources.Single(source => source.Metadata.ClrType == typeof(GuardOriginalB));
        var original = adjacency.Originals.Single(original => original.SourcePaths.Contains(source.Path));
        var candidate = ScopeValues(descriptor);
        candidate.Add("Generation", generation);
        candidate.Add("Kind", (byte)EdgeKind.Undirected);
        var parent = ScopeValues(descriptor);
        parent.Add("Generation", generation);

        var indexedComponents = source.Key!.Components;

        // WHY: Build the native parent locator in the declared key component order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var componentIndex = 0; componentIndex < indexedComponents.Count; componentIndex++)
        {
            var component = indexedComponents[componentIndex];
            var name = "L" + component.Index.ToString(CultureInfo.InvariantCulture);
            var value = component.Path[^1] is nameof(GuardEdgeKey.Kind)
                ? (object)(byte)9
                : "e" + (char)0x0301 + "dge ";

            parent.Add(name, value);
            candidate.Add(name, value);
        }

        parent.Add("Source", original.Slot);

        for (var index = 0; index < original.ScopedPrincipalTuple.Count; index++)
        {
            parent[original.WitnessTuple[index].Name] = original.ScopedPrincipalTuple[index].Name switch
            {
                nameof(GuardOriginalB.Graph) => 7L,
                nameof(GuardOriginalB.Tenant) => 1L,
                nameof(GuardOriginalB.StorageId) => s_originalId,
                nameof(GuardOriginalB.Name) => "e" + (char)0x0301 + "dge ",
                _ => throw new InvalidOperationException("The adversarial parent omitted a physical coordinate."),
            };
        }

        await using (var seed = database.CreateContext())
        {
            await NativeDatabase.InsertMappedFixtureRowAsync(
                seed,
                new GuardOriginalB
                {
                    Graph = 7,
                    Tenant = 1,
                    StorageId = s_originalId,
                    Name = "e" + (char)0x0301 + "dge ",
                    From = FirstName,
                    To = SecondName,
                    FromStorageId = s_firstNode,
                    ToStorageId = s_secondNode,
                    Enabled = false,
                },
                cancellationToken);

            // WHY: This is a real, complete FK parent for hostile private DML. The excluded
            // original and extra map do not establish a legitimate covered Graph owner or rebuild.
            await NativeDatabase.InsertMappedFixtureRowAsync(
                seed,
                map.EntityName,
                parent,
                cancellationToken,
                "Original");

            candidate.Add("Original", parent["Original"]);
        }

        await OpenAsync(host, cancellationToken);
        await writer.Database.OpenConnectionAsync(cancellationToken);
        await WriterReadBasisFixture.OpenOwnedSessionAsync(audit, WriterSnapshotProfile.Default, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        await using var writerTransaction = await writer.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            operation.Binding,
            execution,
            facts,
            cancellationToken);

        var holder = ((MySqlConnection)host.Database.GetDbConnection()).ServerThread;
        var waiter = ((MySqlConnection)writer.Database.GetDbConnection()).ServerThread;
        Task<int>? pending = null;
        WriterLockWaitObservation? blocked = null;
        var originals = -1;
        var affected = -1;
        Exception? failure = null;
        using var watchdog = TestExecutionPolicy.CreateWatchdog(cancellationToken);

        // Act
        try
        {
            using var protection = await operation.Protect(frame, cancellationToken);
            originals = protection.Originals.Count;
            await frame.CompleteAsync(cancellationToken);

            // WHY: Close the Graph frame but keep its Host transaction active before testing whether the independent
            // native writer remains correctly blocked.
            // ReSharper disable once DisposeOnUsingVariable
            await frame.DisposeAsync();
            pending = InsertPhysicalRowAsync(writer, table, candidate, watchdog.Token);
            blocked = await WriterReadBasisFixture.WaitForLockAsync(audit, pending, waiter, holder, watchdog.Token);
            await transaction.RollbackAsync(cancellationToken);
            affected = await pending;
            await writerTransaction.RollbackAsync(cancellationToken);
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = await FinishWaitAsync(transaction, writerTransaction, pending, failure);
        GraphReadCleanup.Throw(failure);
        await using var observer = database.CreateContext();
        var owners = await CountRoleAsync(observer, descriptor, GraphAdjacencyTableRole.MultiOwner, cancellationToken);

        // Assert
        Assert.Equal(0, originals);
        Assert.Equal(1, affected);
        var wait = Assert.IsType<WriterLockWaitObservation>(blocked);
        Assert.Equal(holder, wait.BlockingThreadId);
        Assert.Equal(waiter, wait.WaitingThreadId);
        Assert.Contains(table.TableName, wait.Blocking.Table, StringComparison.Ordinal);
        Assert.Equal("PRIMARY", wait.Blocking.Index);
        Assert.Contains(table.TableName, wait.Requested.Table, StringComparison.Ordinal);
        Assert.Equal(0L, owners);
        Assert.False(facts.EffectsMayHaveDispatched);
        Assert.True(facts.CompletionValidated);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, audit.NativeOpenReaders);
    }

    [Theory]
    [MemberData(nameof(AdjacencyLayouts))]
    public async Task Protect_DistinctMultigraphOwners_ShareTheSameProtectedEndpointsWithoutScopeSerialization(
        string target,
        string layout
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, layout, named: true, cancellationToken);
        await using var first = database.CreateContext();
        await using var second = database.CreateContext();
        await OpenAsync(first, cancellationToken);
        await OpenAsync(second, cancellationToken);
        await using var firstTransaction = await first.Database.BeginTransactionAsync(cancellationToken);
        await using var secondTransaction = await second.Database.BeginTransactionAsync(cancellationToken);
        var firstOperation = Operation(first, named: true, self: false, namedKey: "EDGE");
        var secondOperation = Operation(second, named: true, self: false, namedKey: "OTHER");
        var firstFacts = new MySqlGraphMutationBoundary();
        var secondFacts = new MySqlGraphMutationBoundary();
        var firstExecution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var secondExecution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        await using var firstFrame = await MySqlGraphMutationScope.OpenAsync(
            firstOperation.Binding,
            firstExecution,
            firstFacts,
            cancellationToken);

        await using var secondFrame = await MySqlGraphMutationScope.OpenAsync(
            secondOperation.Binding,
            secondExecution,
            secondFacts,
            cancellationToken);

        using var watchdog = TestExecutionPolicy.CreateWatchdog(cancellationToken);

        // Act
        using var firstProtection = await firstOperation.Protect(firstFrame, cancellationToken);

        // WHY: The first transaction remains open throughout the second operation. A global
        // exclusive scope/endpoint guard cannot pass this progress check merely after cleanup.
        using var secondProtection = await secondOperation.Protect(secondFrame, watchdog.Token);
        var firstGenerations = firstProtection.GenerationState.Generations.ToArray();
        var secondGenerations = secondProtection.GenerationState.Generations.ToArray();
        var firstOriginals = firstProtection.Originals.Count;
        var secondOriginals = secondProtection.Originals.Count;
        await firstFrame.CompleteAsync(cancellationToken);
        await secondFrame.CompleteAsync(cancellationToken);

        // WHY: Close the completed/compensated pair-guard frame before observing retained ownership, rollback
        // disposition and independent native rows.
        // ReSharper disable once DisposeOnUsingVariable
        await firstFrame.DisposeAsync();

        // ReSharper disable once DisposeOnUsingVariable
        await secondFrame.DisposeAsync();

        // Assert
        Assert.Equal([1UL, 2UL], firstGenerations);
        Assert.Equal([1UL, 2UL], secondGenerations);
        Assert.Equal(0, firstOriginals);
        Assert.Equal(0, secondOriginals);
        Assert.True(firstFacts.CompletionValidated);
        Assert.True(secondFacts.CompletionValidated);
        Assert.False(firstFacts.EffectsMayHaveDispatched);
        Assert.False(secondFacts.EffectsMayHaveDispatched);
        Assert.Empty(firstFacts.CleanupFailures);
        Assert.Empty(secondFacts.CleanupFailures);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task BootstrapAsync_ABootstrapGenerationAboveSignedLong_KeepsItsFullUnsignedNativeValue(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, "native", named: false, cancellationToken);
        await using var host = database.CreateContext();
        await OpenAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var binding = host
            .Graph<GuardSimpleGraph>()
            .InGraph(s_scope)
            .Mutations()
            .Binding
            .HostBinding;

        var role = binding.Descriptor.Adjacency!.Tables.Single(table => table.Role is GraphAdjacencyTableRole.Scope);
        var mapping = host.Model.FindEntityType(role.EntityName)!.FindProperty("NextGeneration")!
            .GetRelationalTypeMapping();

        const ulong next = long.MaxValue + 1UL;
        await ExecuteSetupAsync(
            host,
            $$"""
            UPDATE {{
                Table(host, binding.Descriptor, GraphAdjacencyTableRole.Scope)
            }} SET `NextGeneration` = @next
            """,
            [new MySqlGraphParameter("next", mapping, next, false)],
            cancellationToken);

        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(binding, execution, facts, cancellationToken);

        // Act
        using var protection =
            await MySqlGraphWriteProtection.BootstrapAsync(frame, binding, s_scope, cancellationToken);

        var targetGeneration = protection.GenerationState.TargetGeneration;
        ulong actual;
        ulong following;

        await using (var reader = await MySqlGraphCommand.ReadAsync(
            frame.Lease,
            execution,
            $$"""
            SELECT `TargetGeneration`, `NextGeneration` FROM {{
                Table(host, binding.Descriptor, GraphAdjacencyTableRole.Scope)
            }}
            """,
            [],
            cancellationToken))
        {
            await reader.DbDataReader.ReadAsync(cancellationToken);
            actual = reader.DbDataReader.GetFieldValue<ulong>(0);
            following = reader.DbDataReader.GetFieldValue<ulong>(1);
        }

        await frame.CompleteAsync(cancellationToken);

        // WHY: Close the completed/compensated pair-guard frame before observing retained ownership, rollback
        // disposition and independent native rows.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();

        // Assert
        Assert.Equal(next, targetGeneration);
        Assert.Equal(next, actual);
        Assert.Equal(next + 1UL, following);
        Assert.Equal(2UL, protection.GenerationState.ActiveGeneration);
        Assert.True(facts.EffectsMayHaveDispatched);
        Assert.True(facts.CompletionValidated);
        Assert.Empty(facts.CleanupFailures);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task BootstrapAsync_AnExhaustedGenerationCounter_CannotWrapOrDispatchATarget(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, "native", named: false, cancellationToken);
        await using var host = database.CreateContext();
        await OpenAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var binding = host
            .Graph<GuardSimpleGraph>()
            .InGraph(s_scope)
            .Mutations()
            .Binding
            .HostBinding;

        var role = binding.Descriptor.Adjacency!.Tables.Single(table => table.Role is GraphAdjacencyTableRole.Scope);
        var mapping = host.Model.FindEntityType(role.EntityName)!.FindProperty("NextGeneration")!
            .GetRelationalTypeMapping();

        await ExecuteSetupAsync(
            host,
            $$"""
            UPDATE {{
                Table(host, binding.Descriptor, GraphAdjacencyTableRole.Scope)
            }} SET `NextGeneration` = @next
            """,
            [new MySqlGraphParameter("next", mapping, ulong.MaxValue, false)],
            cancellationToken);

        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(binding, execution, facts, cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            using var unexpected = await MySqlGraphWriteProtection.BootstrapAsync(
                frame,
                binding,
                s_scope,
                cancellationToken);
        });

        await frame.CompensateAsync(failure!, cancellationToken);

        // WHY: Close the completed/compensated pair-guard frame before observing retained ownership, rollback
        // disposition and independent native rows.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();
        var generations = await CountRoleAsync(
            host,
            binding.Descriptor,
            GraphAdjacencyTableRole.Generation,
            cancellationToken);

        var targets = await ScalarAsync(
            host,
            $$"""
            SELECT COUNT(*) FROM {{
                Table(host, binding.Descriptor, GraphAdjacencyTableRole.Scope)
            }} WHERE `TargetGeneration` IS NOT NULL
            """,
            cancellationToken);

        // Assert
        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(failure)
                .Reason);

        Assert.Equal(2L, generations);
        Assert.Equal(0L, targets);
        Assert.False(facts.EffectsMayHaveDispatched);
        Assert.Same(failure, facts.PrimaryFailure);
        Assert.True(facts.MarkerRolledBack);
        Assert.Empty(facts.CleanupFailures);
    }

    private async Task<NativeDatabase> CreateAsync(
        string target,
        string layout,
        bool named,
        CancellationToken cancellationToken,
        bool initialize = true,
        bool fixedInstance = false,
        bool nested = false,
        bool joined = false,
        string family = "same",
        bool present = false
    )
    {
        var database = await _servers.CreateDatabaseAsync(
            target,
            model => Configure(
                model,
                layout,
                named,
                fixedInstance,
                nested,
                joined,
                family),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        try
        {
            await using var seed = database.CreateContext();
            List<object> rows = [];

            foreach (var graph in new[] { 7L, 8L })
            {
                rows.Add(
                    new GuardScope
                    {
                        Graph = graph,
                        Tenant = 1,
                        Sentinel = 1,
                    });

                rows.Add(
                    new GuardNode
                    {
                        Graph = graph,
                        Tenant = 1,
                        StorageId = s_firstNode,
                        Name = FirstName,
                        Enabled = true,
                        Payload = "first",
                    });

                rows.Add(
                    new GuardNode
                    {
                        Graph = graph,
                        Tenant = 1,
                        StorageId = s_secondNode,
                        Name = SecondName,
                        Enabled = true,
                        Payload = "second",
                    });

                if (family is not "same")
                {
                    rows.Add(
                        new GuardOtherNode
                        {
                            Graph = graph,
                            Tenant = 1,
                            StorageId = s_firstNode,
                            Name = FirstName,
                            Enabled = true,
                        });

                    rows.Add(
                        new GuardOtherNode
                        {
                            Graph = graph,
                            Tenant = 1,
                            StorageId = s_secondNode,
                            Name = SecondName,
                            Enabled = true,
                        });
                }

                rows.Add(
                    new GuardOriginalB
                    {
                        Graph = graph,
                        Tenant = 1,
                        StorageId = s_firstNode,
                        Name = "0",
                        From = "0",
                        To = "0",
                        FromStorageId = s_firstNode,
                        ToStorageId = s_secondNode,
                        Enabled = false,
                        Payload = "lower-fence",
                    });

                rows.Add(
                    new GuardOriginalB
                    {
                        Graph = graph,
                        Tenant = 1,
                        StorageId = s_secondNode,
                        Name = "zzzz",
                        From = "zzzz",
                        To = "zzzz",
                        FromStorageId = s_firstNode,
                        ToStorageId = s_secondNode,
                        Enabled = false,
                        Payload = "upper-fence",
                    });
            }

            if (present)
            {
                rows.Add(
                    new GuardOriginalB
                    {
                        Graph = 7,
                        Tenant = 1,
                        StorageId = s_originalId,
                        Name = "e" + (char)0x0301 + "dge ",
                        From = SecondName,
                        To = FirstName,
                        FromStorageId = s_secondNode,
                        ToStorageId = s_firstNode,
                        Enabled = true,
                        Payload = "protected-original",
                    });
            }

            if (layout is "none")
            {
                seed.AddRange(rows);
                await seed.SaveChangesAsync(cancellationToken);
            }
            else
            {
                for (var index = 0; index < rows.Count; index++)
                {
                    await NativeDatabase.InsertMappedFixtureRowAsync(seed, rows[index], cancellationToken);
                }
            }

            if (layout is not "none" && initialize)
            {
                await InitializeKnownRelationAsync(seed, named, present, cancellationToken);
            }

            return database;
        }
        catch (Exception primary)
        {
            var failure = await GraphReadCleanup.CaptureAsync(database, primary);
            GraphReadCleanup.Throw(failure);

            throw;
        }
    }

    /// <summary>
    /// Builds an explicit zero/one-original fixture relation independently of the production rebuild.
    /// </summary>
    private static async Task InitializeKnownRelationAsync(
        NativeContext context,
        bool named,
        bool present,
        CancellationToken cancellationToken
    )
    {
        var descriptor = GraphModelMapping.Get(
            context.Model,
            named
                ? typeof(GuardNamedGraph)
                : typeof(GuardSimpleGraph));

        var adjacency = descriptor.Adjacency!;
        var shape = descriptor.StorageShape!;
        var headerRole = adjacency.Tables.Single(role => role.Role is GraphAdjacencyTableRole.Scope);
        var generationRole = adjacency.Tables.Single(role => role.Role is GraphAdjacencyTableRole.Generation);
        var header = ScopeValues(descriptor);
        header.Add("NextGeneration", 3UL);
        await NativeDatabase.InsertMappedFixtureRowAsync(context, headerRole.EntityName, header, cancellationToken);
        List<Dictionary<string, object>> generations = [];

        foreach (var number in new[] { 1UL, 2UL })
        {
            var generation = ScopeValues(descriptor);
            generation.Add("Generation", number);
            generation.Add("ShapeFormat", shape.Format);
            generation.Add("ShapeDigest", Convert.FromHexString(shape.DigestHex));
            generation.Add("ShapeDocument", Encoding.UTF8.GetBytes(shape.Document));
            generation.Add("CoverageValidated", (byte)0);
            await NativeDatabase.InsertMappedFixtureRowAsync(
                context,
                generationRole.EntityName,
                generation,
                cancellationToken);

            generations.Add(generation);
        }

        var compact = adjacency.Tables.SingleOrDefault(role => role.Role is GraphAdjacencyTableRole.CompactNode);

        var nodes = new Dictionary<(ulong Generation, Guid Principal), Dictionary<string, object>>();

        if (compact is not null)
        {
            var witness = adjacency.Endpoints.Single(endpoint => endpoint.Side is GraphAdjacencyEndpointSide.Node);

            foreach (var number in new[] { 1UL, 2UL })
            {
                foreach (var pair in new[] { (s_firstNode, FirstName), (s_secondNode, SecondName) })
                {
                    var node = ScopeValues(descriptor);
                    node.Add("Generation", number);
                    var key = descriptor.Sources.Single(source => source.Kind is GraphSourceKind.HostNode)
                        .Key!;

                    var indexedComponents = key.Components;

                    // WHY: Populate native node coordinates in the declared canonical component order.
                    // ReSharper disable once ForCanBeConvertedToForeach
                    for (var componentIndex = 0; componentIndex < indexedComponents.Count; componentIndex++)
                    {
                        var component = indexedComponents[componentIndex];
                        node.Add(
                            "N" + component.Index.ToString(CultureInfo.InvariantCulture),
                            component.Path[^1] is nameof(GuardNodeKey.Kind)
                                ? (byte)7
                                : pair.Item2);
                    }

                    for (var index = 0; index < witness.PrincipalTuple.Count; index++)
                    {
                        node[witness.WitnessTuple[index].Name] = witness.PrincipalTuple[index].Name switch
                        {
                            nameof(GuardNode.Graph) => 7L,
                            nameof(GuardNode.Tenant) => 1L,
                            nameof(GuardNode.Name) => pair.Item2,
                            nameof(GuardNode.StorageId) => pair.Item1,
                            _ => throw new InvalidOperationException("The fixture omitted a real endpoint witness."),
                        };
                    }

                    await NativeDatabase.InsertMappedFixtureRowAsync(
                        context,
                        compact.EntityName,
                        node,
                        cancellationToken,
                        "Node");

                    nodes.Add((number, pair.Item1), node);
                }
            }
        }

        if (present)
        {
            await SeedKnownOriginalAsync(context, descriptor, nodes, cancellationToken);
        }

        // WHY: This independent setup has exactly two participating nodes and either no original
        // or one explicitly known reversed original. Bootstrap itself always writes coverage zero.
        var firstCount = await context
            .Set<GuardOriginalA>()
            .Where(row => row.Graph == 7 && row.Enabled)
            .CountAsync(cancellationToken);

        var secondCount = await context
            .Set<GuardOriginalB>()
            .Where(row => row.Graph == 7 && row.Enabled)
            .CountAsync(cancellationToken);

        var arcRole = named
            ? GraphAdjacencyTableRole.MultiArc
            : GraphAdjacencyTableRole.SimpleArc;

        var arcCount = await CountRoleAsync(context, descriptor, arcRole, cancellationToken);

        if (firstCount != 0
            || secondCount
            != (present
                ? 1
                : 0)
            || arcCount
            != (present
                ? 4
                : 0))
        {
            throw new InvalidOperationException("The explicit fixture relation differs from its complete population.");
        }

        // WHY: Coverage participates in the generation's native referenced key. Update the
        // verified database state directly while Active is still NULL; EF cannot mutate a tracked key.
        // The independent oracle does not leave tracked private rows after the native transition.
        var covered = await ExecuteSetupAsync(
            context,
            $$"""
            UPDATE {{
                Table(context, descriptor, GraphAdjacencyTableRole.Generation)
            }} SET `CoverageValidated` = 1 WHERE `Generation` IN (1,2)
            """,
            [],
            cancellationToken);

        if (covered != generations.Count)
        {
            throw new InvalidOperationException("The fixture did not validate its exact complete generation set.");
        }

        var headerMetadata = context.Model.FindEntityType(headerRole.EntityName)!;
        List<MySqlGraphParameter> parameters =
        [
            new(
                "shape",
                headerMetadata.FindProperty("ActiveShape")!.GetRelationalTypeMapping(),
                Convert.FromHexString(shape.DigestHex),
                false),
        ];

        var store = StoreObjectIdentifier.Table(headerRole.TableName, headerRole.Schema);
        var helper = context.GetService<ISqlGenerationHelper>();
        List<string> predicates = [];

        var keyProperties = headerMetadata.FindPrimaryKey()!.Properties;

        // WHY: Bind scope predicates in the declared header primary-key tuple order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var propertyIndex = 0; propertyIndex < keyProperties.Count; propertyIndex++)
        {
            var property = keyProperties[propertyIndex];
            var name = "scope" + parameters.Count.ToString(CultureInfo.InvariantCulture);
            parameters.Add(
                new MySqlGraphParameter(
                    name,
                    property.GetRelationalTypeMapping(),
                    header[property.Name],
                    false));

            predicates.Add($$"""{{helper.DelimitIdentifier(property.GetColumnName(store)!)}} = @{{name}}""");
        }

        var activated = await ExecuteSetupAsync(
            context,
            $$"""
            UPDATE {{Table(context, descriptor, GraphAdjacencyTableRole.Scope)}}
            SET `ActiveGeneration` = 2, `ActiveShape` = @shape, `ActiveProof` = 1
            WHERE {{string.Join(" AND ", predicates)}} AND `ActiveGeneration` IS NULL
            """,
            parameters,
            cancellationToken);

        if (activated != 1)
        {
            throw new InvalidOperationException("The fixture did not activate its one validated scope tuple.");
        }
    }

    /// <summary>
    /// Persists two explicit orientations of the fixture's reversed original in each retained generation.
    /// </summary>
    private static async Task SeedKnownOriginalAsync(
        NativeContext context,
        GraphModelDescriptor descriptor,
        Dictionary<(ulong Generation, Guid Principal), Dictionary<string, object>> nodes,
        CancellationToken cancellationToken
    )
    {
        var adjacency = descriptor.Adjacency!;
        var source = descriptor.Sources.Single(candidate => candidate.Kind is GraphSourceKind.Edge
            && candidate.Metadata.ClrType == typeof(GuardOriginalB));

        var arcRole = descriptor.IsMultigraph
            ? GraphAdjacencyTableRole.MultiArc
            : GraphAdjacencyTableRole.SimpleArc;

        var arcTable = adjacency.Tables.Single(table => table.Role == arcRole);
        var ownerTable = adjacency.Tables.Single(table => table.Role
            == (descriptor.IsMultigraph
                ? GraphAdjacencyTableRole.MultiOwner
                : GraphAdjacencyTableRole.SimpleArc));

        var originalMap = adjacency.Tables.SingleOrDefault(table =>
            table.Role is GraphAdjacencyTableRole.CompactOriginal);

        var original = adjacency.Originals.Single(candidate => candidate.SourcePaths.Contains(source.Path));

        foreach (var generation in new[] { 1UL, 2UL })
        {
            Dictionary<string, object>? mappedOriginal = null;

            if (originalMap is not null)
            {
                mappedOriginal = NewRow(generation);
                Logical(mappedOriginal);
                OriginalWitness(mappedOriginal);
                await NativeDatabase.InsertMappedFixtureRowAsync(
                    context,
                    originalMap.EntityName,
                    mappedOriginal,
                    cancellationToken,
                    "Original");
            }

            if (descriptor.IsMultigraph)
            {
                var owner = NewRow(generation);
                owner.Add("Kind", (byte)EdgeKind.Undirected);
                Logical(owner);
                OriginalReference(owner, mappedOriginal);
                await NativeDatabase.InsertMappedFixtureRowAsync(
                    context,
                    ownerTable.EntityName,
                    owner,
                    cancellationToken);
            }

            // WHY: These are independent expected fixture directions, not GraphArcSet output.
            // Orientation zero preserves the actual B original (second -> first); one reverses it.
            foreach (var orientation in new[] { (byte)0, (byte)1 })
            {
                var from = orientation == 0
                    ? s_secondNode
                    : s_firstNode;

                var to = orientation == 0
                    ? s_firstNode
                    : s_secondNode;

                var arc = NewRow(generation);
                arc.Add("Kind", (byte)EdgeKind.Undirected);
                arc.Add("Orientation", orientation);
                Logical(arc);

                if (!descriptor.IsMultigraph)
                {
                    OriginalReference(arc, mappedOriginal);
                }

                if (nodes.Count > 0)
                {
                    arc.Add("FromNode", nodes[(generation, from)]["Node"]);
                    arc.Add("ToNode", nodes[(generation, to)]["Node"]);
                }
                else
                {
                    Canonical(arc, "F", from);
                    Canonical(arc, "T", to);

                    foreach (var endpoint in adjacency.Endpoints.Where(endpoint => endpoint.Side
                        is GraphAdjacencyEndpointSide.From or GraphAdjacencyEndpointSide.To))
                    {
                        var principal = endpoint.Side is GraphAdjacencyEndpointSide.From
                            ? from
                            : to;

                        for (var index = 0; index < endpoint.PrincipalTuple.Count; index++)
                        {
                            arc[endpoint.WitnessTuple[index].Name] = Principal(
                                endpoint.PrincipalTuple[index].Name,
                                principal);
                        }
                    }
                }

                await NativeDatabase.InsertMappedFixtureRowAsync(context, arcTable.EntityName, arc, cancellationToken);
            }
        }

        return;

        Dictionary<string, object> NewRow(
            ulong generation
        )
        {
            var row = ScopeValues(descriptor);
            row.Add("Generation", generation);

            return row;
        }

        void Logical(
            Dictionary<string, object> row
        )
        {
            if (!descriptor.IsMultigraph)
            {
                return;
            }

            var indexedComponents = source.Key!.Components;

            // WHY: Populate native locator columns in the declared key component order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var componentIndex = 0; componentIndex < indexedComponents.Count; componentIndex++)
            {
                var component = indexedComponents[componentIndex];
                row.Add(
                    "L" + component.Index.ToString(CultureInfo.InvariantCulture),
                    component.Path[^1] switch
                    {
                        nameof(GuardEdgeKey.Kind) => (byte)9,
                        nameof(GuardEdgeKey.Name) => "e" + (char)0x0301 + "dge ",
                        _ => throw new InvalidOperationException("The fixture omitted a logical original coordinate."),
                    });
            }
        }

        void OriginalReference(
            Dictionary<string, object> row,
            Dictionary<string, object>? map
        )
        {
            if (map is not null)
            {
                row.Add("Original", map["Original"]);

                return;
            }

            OriginalWitness(row);
        }

        void OriginalWitness(
            Dictionary<string, object> row
        )
        {
            var entity = context.Model.FindEntityType(original.WitnessTuple[0].EntityName)!;

            if (entity.FindProperty("Source") is not null)
            {
                row.Add("Source", original.Slot);
            }

            for (var index = 0; index < original.ScopedPrincipalTuple.Count; index++)
            {
                row[original.WitnessTuple[index].Name] = original.ScopedPrincipalTuple[index].Name switch
                {
                    nameof(GuardOriginalB.Graph) => 7L,
                    nameof(GuardOriginalB.Tenant) => 1L,
                    nameof(GuardOriginalB.StorageId) => s_originalId,
                    nameof(GuardOriginalB.Name) => "e" + (char)0x0301 + "dge ",
                    _ => throw new InvalidOperationException("The fixture omitted an original witness coordinate."),
                };
            }
        }

        void Canonical(
            Dictionary<string, object> row,
            string prefix,
            Guid principal
        )
        {
            var indexedComponents = descriptor.Sources.Single(candidate => candidate.Kind is GraphSourceKind.HostNode)
                .Key!.Components;

            // WHY: Write canonical endpoint coordinates in their declared key component order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var componentIndex = 0; componentIndex < indexedComponents.Count; componentIndex++)
            {
                var component = indexedComponents[componentIndex];
                row.Add(
                    prefix + component.Index.ToString(CultureInfo.InvariantCulture),
                    component.Path[^1] switch
                    {
                        nameof(GuardNodeKey.Kind) => (byte)7,
                        nameof(GuardNodeKey.Name) => principal == s_firstNode
                            ? FirstName
                            : SecondName,
                        _ => throw new InvalidOperationException(
                            "The fixture omitted a canonical endpoint coordinate."),
                    });
            }
        }

        static object Principal(
            string name,
            Guid principal
        ) => name switch
        {
            nameof(GuardNode.Graph) => 7L,
            nameof(GuardNode.Tenant) => 1L,
            nameof(GuardNode.StorageId) => principal,
            nameof(GuardNode.Name) => principal == s_firstNode
                ? FirstName
                : SecondName,
            _ => throw new InvalidOperationException("The fixture omitted a complete endpoint witness."),
        };
    }

    private static Dictionary<string, object> ScopeValues(
        GraphModelDescriptor descriptor
    )
    {
        var values = new Dictionary<string, object>(StringComparer.Ordinal);
        var key = descriptor
            .Sources
            .Select(source => source.GraphKey)
            .First(candidate => candidate is not null)!;

        var indexedComponents = key.Components;

        // WHY: Populate native scope coordinates in the declared key component order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var componentIndex = 0; componentIndex < indexedComponents.Count; componentIndex++)
        {
            var component = indexedComponents[componentIndex];
            values.Add(
                "S" + component.Index.ToString(CultureInfo.InvariantCulture),
                component.Path[^1] switch
                {
                    nameof(GuardScopeKey.Domain) => (object)(byte)4,
                    nameof(GuardScopeKey.Tenant) => 1L,
                    nameof(GuardScopeKey.Graph) => 7L,
                    _ => throw new InvalidOperationException("The fixture omitted a real scope coordinate."),
                });
        }

        return values;
    }

    private static PlannedOperation Operation(
        NativeContext context,
        bool named,
        bool self,
        bool reverse = false,
        string namedKey = "EDGE"
    )
    {
        var from = new GuardNodeKey(7, "RESUME");
        var to = new GuardNodeKey(
            7,
            self
                ? FirstName
                : SecondName);

        if (reverse)
        {
            (from, to) = (to, from);
        }

        var structure = new EdgeInput<GuardNodeKey>(from, to);

        if (named)
        {
            var binding = context
                .Graph<GuardNamedGraph>()
                .InGraph(s_scope)
                .Mutations()
                .Binding;

            var request = new GraphEdgeAddRequest<GuardScopeKey, GuardNodeKey, GuardEdgeKey>(
                binding,
                new GuardEdgeKey(9, namedKey),
                structure,
                default);

            return new PlannedOperation(
                binding.HostBinding,
                (frame, cancellationToken) => MySqlGraphWriteProtection.LocalAsync(frame, request, cancellationToken));
        }

        var simpleBinding = context
            .Graph<GuardSimpleGraph>()
            .InGraph(s_scope)
            .Mutations()
            .Binding;

        var simple = new GraphEdgeAddRequest<GuardScopeKey, GuardNodeKey, SimpleEdgeKey<GuardNodeKey>>(
            simpleBinding,
            new SimpleEdgeKey<GuardNodeKey>(from, to, EdgeKind.Undirected),
            structure,
            default);

        return new PlannedOperation(
            simpleBinding.HostBinding,
            (frame, cancellationToken) => MySqlGraphWriteProtection.LocalAsync(frame, simple, cancellationToken));
    }

    private static PlannedOperation Removal(
        NativeContext context,
        bool named
    )
    {
        if (named)
        {
            var binding = context
                .Graph<GuardNamedGraph>()
                .InGraph(s_scope)
                .Mutations()
                .Binding;

            var request = new GraphEdgeRemoveRequest<GuardScopeKey, GuardNodeKey, GuardEdgeKey>(
                binding,
                new GuardEdgeKey(9, "EDGE"),
                default);

            return new PlannedOperation(
                binding.HostBinding,
                (frame, cancellationToken) => MySqlGraphWriteProtection.LocalAsync(frame, request, cancellationToken));
        }

        var simpleBinding = context
            .Graph<GuardSimpleGraph>()
            .InGraph(s_scope)
            .Mutations()
            .Binding;

        var simple = new GraphEdgeRemoveRequest<GuardScopeKey, GuardNodeKey, SimpleEdgeKey<GuardNodeKey>>(
            simpleBinding,
            new SimpleEdgeKey<GuardNodeKey>(
                new GuardNodeKey(7, "RESUME"),
                new GuardNodeKey(7, SecondName),
                EdgeKind.Undirected),
            default);

        return new PlannedOperation(
            simpleBinding.HostBinding,
            (frame, cancellationToken) => MySqlGraphWriteProtection.LocalAsync(frame, simple, cancellationToken));
    }

    /// <summary>Releases the real holder before draining its waiter while retaining the first failure.</summary>
    private static async Task<Exception?> FinishWaitAsync(
        IDbContextTransaction holder,
        IDbContextTransaction writer,
        Task<int>? pending,
        Exception? failure
    )
    {
        failure = await RollbackAsync(holder, failure);

        if (pending is not null)
        {
            try
            {
                await pending;
            }
            catch (Exception cleanup)
            {
                if (!ReferenceEquals(failure, cleanup))
                {
                    failure = GraphReadCleanup.Combine(failure, cleanup);
                }
            }
        }

        failure = await RollbackAsync(writer, failure);

        return failure;

        static async Task<Exception?> RollbackAsync(
            IDbContextTransaction transaction,
            Exception? currentFailure
        )
        {
            if (transaction.GetDbTransaction()
                .Connection is null)
            {
                return currentFailure;
            }

            try
            {
                await transaction.RollbackAsync(CancellationToken.None);
            }
            catch (Exception cleanup)
            {
                return GraphReadCleanup.Combine(currentFailure, cleanup);
            }

            return currentFailure;
        }
    }

    private static async Task OpenAsync(
        NativeContext context,
        CancellationToken cancellationToken
    )
    {
        await context.Database.OpenConnectionAsync(cancellationToken);
        await MySqlTestSessionFacts.ApplySnapshotProfileAsync(context, false, cancellationToken);
    }

    private static WriterReadBasisContext Observer(
        NativeDatabase database
    )
    {
        var options = new DbContextOptionsBuilder<WriterReadBasisContext>();
        database.ConfigureOptions(
            options,
            pooling: false,
            reset: true,
            configureServices: static services =>
                services.Replace(
                    ServiceDescriptor.Singleton<
                        IModelCacheKeyFactory, WriterReadBasisModelCacheKeyFactory>()));

        var context = new WriterReadBasisContext(options.Options, WriterReadFilterProfile.Flat)
        {
            NativeLockObservationGate = database.NativeLockObservationGate,
        };

        database.TrackContext(context);

        return context;
    }

    private static async Task<int> InsertOriginalAsync(
        NativeContext context,
        Type rowType,
        Guid id,
        string from,
        string to,
        string name,
        bool enabled,
        CancellationToken cancellationToken,
        long graph = 7
    )
    {
        var metadata = context.Model.FindEntityType(rowType)!;
        var table = StoreObjectIdentifier.Table(metadata.GetTableName()!, metadata.GetSchema());
        var helper = context.GetService<ISqlGenerationHelper>();
        var values = new Dictionary<string, object>
        {
            ["Graph"] = graph,
            ["Tenant"] = 1L,
            ["StorageId"] = id,
            ["From"] = from,
            ["To"] = to,
            ["Name"] = name,
            ["Enabled"] = enabled,
            ["Deleted"] = false,
            ["Payload"] = "competitor",
        };

        await using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = context.Database.CurrentTransaction!.GetDbTransaction();
        List<string> columns = [];
        List<string> parameters = [];

        foreach (var (propertyName, value) in values)
        {
            var property = metadata.FindProperty(propertyName)!;
            var parameter = "value" + parameters.Count.ToString(CultureInfo.InvariantCulture);
            columns.Add(helper.DelimitIdentifier(property.GetColumnName(table)!));
            parameters.Add($$"""@{{parameter}}""");
            command.Parameters.Add(
                property
                    .GetRelationalTypeMapping()
                    .CreateParameter(
                        command,
                        parameter,
                        value,
                        false));
        }

        command.CommandText = $$"""
            INSERT INTO {{helper.DelimitIdentifier(table.Name, table.Schema)}} ({{string.Join(", ", columns)}})
            VALUES ({{string.Join(", ", parameters)}})
            """;

        return await command.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <summary>
    /// Inserts an explicit adversarial fixture row using its actual scalar mappings and physical columns.
    /// </summary>
    private static Task<int> InsertPhysicalRowAsync(
        NativeContext context,
        GraphAdjacencyTableDescriptor table,
        IReadOnlyDictionary<string, object> row,
        CancellationToken cancellationToken
    )
    {
        var metadata = context.Model.FindEntityType(table.EntityName)!;
        var store = StoreObjectIdentifier.Table(table.TableName, table.Schema);
        var helper = context.GetService<ISqlGenerationHelper>();
        List<string> columns = [];
        List<string> values = [];
        List<MySqlGraphParameter> parameters = [];

        foreach (var property in metadata.GetProperties())
        {
            var name = "value" + parameters.Count.ToString(CultureInfo.InvariantCulture);
            parameters.Add(
                new MySqlGraphParameter(
                    name,
                    property.GetRelationalTypeMapping(),
                    row.GetValueOrDefault(property.Name),
                    property.IsNullable));

            columns.Add(helper.DelimitIdentifier(property.GetColumnName(store)!));
            values.Add($$"""@{{name}}""");
        }

        return ExecuteSetupAsync(
            context,
            $$"""
            INSERT INTO {{helper.DelimitIdentifier(table.TableName, table.Schema)}}
            ({{string.Join(", ", columns)}}) VALUES ({{string.Join(", ", values)}})
            """,
            parameters,
            cancellationToken);
    }

    private static string IncludeNoAutoValueOnZero(
        string mode
    )
    {
        if (mode
            .Split(',')
            .Contains("NO_AUTO_VALUE_ON_ZERO", StringComparer.Ordinal))
        {
            return mode;
        }

        return mode.Length is 0
            ? "NO_AUTO_VALUE_ON_ZERO"
            : mode + ",NO_AUTO_VALUE_ON_ZERO";
    }

    private static async Task<string> StringScalarAsync(
        NativeContext context,
        string sql,
        CancellationToken cancellationToken
    )
    {
        await using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.CommandText = sql;
        command.Transaction = context.Database.CurrentTransaction?.GetDbTransaction();

        return (string)(await command.ExecuteScalarAsync(cancellationToken))!;
    }

    /// <summary>
    /// Executes fixture-owned setup with delimited metadata identifiers and actual mapped parameters.
    /// </summary>
    private static async Task<int> ExecuteSetupAsync(
        NativeContext context,
        string sql,
        List<MySqlGraphParameter> parameters,
        CancellationToken cancellationToken
    )
    {
        await context.Database.OpenConnectionAsync(cancellationToken);
        Exception? failure = null;
        var affected = 0;

        try
        {
            await using var command = context
                .Database
                .GetDbConnection()
                .CreateCommand();

            command.CommandText = sql;
            command.Transaction = context.Database.CurrentTransaction?.GetDbTransaction();

            // WHY: Bind setup parameters in the declared native parameter-list order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < parameters.Count; index++)
            {
                var parameter = parameters[index];
                command.Parameters.Add(
                    parameter.Mapping.CreateParameter(
                        command,
                        parameter.Name,
                        parameter.Value,
                        parameter.IsNullable));
            }

            affected = await command.ExecuteNonQueryAsync(cancellationToken);
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        try
        {
            await context.Database.CloseConnectionAsync();
        }
        catch (Exception cleanup)
        {
            failure = GraphReadCleanup.Combine(failure, cleanup);
        }

        GraphReadCleanup.Throw(failure);

        return affected;
    }

    private static string Table(
        NativeContext context,
        GraphModelDescriptor descriptor,
        GraphAdjacencyTableRole role
    )
    {
        var table = descriptor.Adjacency!.Tables.Single(candidate => candidate.Role == role);

        return context
            .GetService<ISqlGenerationHelper>()
            .DelimitIdentifier(table.TableName, table.Schema);
    }

    private static Task<long> CountRoleAsync(
        NativeContext context,
        GraphModelDescriptor descriptor,
        GraphAdjacencyTableRole role,
        CancellationToken cancellationToken
    ) => ScalarAsync(
        context,
        $$"""SELECT COUNT(*) FROM {{Table(context, descriptor, role)}}""",
        cancellationToken);

    private static Task<long> CountAsync(
        NativeContext context,
        string table,
        CancellationToken cancellationToken
    ) => ScalarAsync(
        context,
        $$"""
        SELECT COUNT(*) FROM {{
            context
                .GetService<ISqlGenerationHelper>()
                .DelimitIdentifier(table)
        }} WHERE `Graph` = 7 AND `Tenant` = 1
        """,
        cancellationToken);

    private static async Task<long> ScalarAsync(
        NativeContext context,
        string sql,
        CancellationToken cancellationToken
    )
    {
        await context.Database.OpenConnectionAsync(cancellationToken);

        try
        {
            return Convert.ToInt64(
                await GraphTemporaryWorksetTests.ScalarAsync(context, sql, cancellationToken),
                CultureInfo.InvariantCulture);
        }
        finally
        {
            await context.Database.CloseConnectionAsync();
        }
    }

    private static void Configure(
        ModelBuilder model,
        string layout,
        bool named,
        bool fixedInstance,
        bool nested,
        bool joined,
        string family,
        bool ambiguousNode = false
    )
    {
        model
            .Entity<GuardScope>()
            .ToTable("GuardScopes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.Graph,
                row.Tenant,
            });

        var node = model.Entity<GuardNode>();
        node
            .ToTable("GuardNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.Graph,
                row.Tenant,
                row.StorageId,
            });

        node
            .Property(row => row.StorageId)
            .HasConversion<string>()
            .HasColumnType("char(36)")
            .UseCollation("utf8mb4_bin")
            .ValueGeneratedNever();

        node
            .Property(row => row.Name)
            .HasMaxLength(80)
            .UseCollation("utf8mb4_unicode_ci");

        node
            .Property(row => row.Payload)
            .HasMaxLength(512);

        node.HasAlternateKey(row => new
        {
            row.Graph,
            row.Tenant,
            row.Name,
        });

        node.HasQueryFilter(row => !row.Deleted);
        if (family is not "same")
        {
            var other = model
                .Entity<GuardOtherNode>()
                .ToTable("GuardOtherNodes")
                .UseStorageEngine("InnoDB");

            other.HasKey(row => new
            {
                row.Graph,
                row.Tenant,
                row.StorageId,
            });

            other
                .Property(row => row.StorageId)
                .HasConversion<string>()
                .HasColumnType("char(36)")
                .UseCollation("utf8mb4_bin")
                .ValueGeneratedNever();

            other
                .Property(row => row.Name)
                .HasMaxLength(80)
                .UseCollation("utf8mb4_unicode_ci");

            other.HasAlternateKey(row => new
            {
                row.Graph,
                row.Tenant,
                row.Name,
            });
        }
        else
        {
            model.Ignore<GuardOtherNode>();
        }

        Physical<GuardOriginalA>(model, "GuardOriginalA", joined, family);
        Physical<GuardOriginalB>(model, "GuardOriginalB", joined, family);

        if (nested)
        {
            var rule = model
                .Entity<GuardRule>()
                .ToTable("GuardRules")
                .UseStorageEngine("InnoDB");

            rule.HasKey(row => row.Id);
            rule.Property<long>("GuardNodeGraph");
            rule.Property<long>("GuardNodeTenant");

            // WHY: The actual principal uses a converted char(36) GUID with binary UTF8 comparison.
            // Explicitly copy that FK representation rather than inheriting the table's unicode_ci default.
            rule
                .Property<Guid>("GuardNodeStorageId")
                .HasConversion<string>()
                .HasColumnType("char(36)")
                .UseCollation("utf8mb4_bin");

            rule
                .HasOne<GuardNode>()
                .WithMany(row => row.Rules)
                .HasForeignKey("GuardNodeGraph", "GuardNodeTenant", "GuardNodeStorageId");
        }
        else
        {
            node.Ignore(row => row.Rules);
            model.Ignore<GuardRule>();
        }

        if (joined)
        {
            if (family is "same")
            {
                model
                    .Entity<GuardOriginalA>()
                    .HasOne(row => row.FromNode)
                    .WithMany()
                    .HasForeignKey(row => new
                    {
                        row.Graph,
                        row.Tenant,
                        row.FromStorageId,
                    })
                    .OnDelete(DeleteBehavior.Restrict);
            }
            else
            {
                model
                    .Entity<GuardOriginalA>()
                    .HasOne(row => row.OtherFromNode)
                    .WithMany()
                    .HasForeignKey(row => new
                    {
                        row.Graph,
                        row.Tenant,
                        row.FromStorageId,
                    })
                    .OnDelete(DeleteBehavior.Restrict);
            }

            if (family is "disjoint")
            {
                model
                    .Entity<GuardOriginalA>()
                    .HasOne(row => row.OtherToNode)
                    .WithMany()
                    .HasForeignKey(row => new
                    {
                        row.Graph,
                        row.Tenant,
                        row.ToStorageId,
                    })
                    .OnDelete(DeleteBehavior.Restrict);
            }
            else
            {
                model
                    .Entity<GuardOriginalA>()
                    .HasOne(row => row.ToNode)
                    .WithMany()
                    .HasForeignKey(row => new
                    {
                        row.Graph,
                        row.Tenant,
                        row.ToStorageId,
                    })
                    .OnDelete(DeleteBehavior.Restrict);
            }

            model
                .Entity<GuardOriginalB>()
                .HasOne(row => row.FromNode)
                .WithMany()
                .HasForeignKey(row => new
                {
                    row.Graph,
                    row.Tenant,
                    row.FromStorageId,
                })
                .OnDelete(DeleteBehavior.Restrict);

            model
                .Entity<GuardOriginalB>()
                .HasOne(row => row.ToNode)
                .WithMany()
                .HasForeignKey(row => new
                {
                    row.Graph,
                    row.Tenant,
                    row.ToStorageId,
                })
                .OnDelete(DeleteBehavior.Restrict);
        }

        model
            .Entity<GuardOriginalA>()
            .HasQueryFilter(row => !row.Deleted);

        model
            .Entity<GuardOriginalB>()
            .HasQueryFilter(row => !row.Deleted);

        var scope = GraphKey.Components(
            (GuardScopeKey value) => new
            {
                value.Domain,
                value.Tenant,
                value.Graph,
            },
            parts => new GuardScopeKey(parts.Domain, parts.Tenant, parts.Graph));

        var key = GraphKey.Components(
            (GuardNodeKey value) => new
            {
                value.Kind,
                value.Name,
            },
            parts => new GuardNodeKey(parts.Kind, parts.Name));

        var edge = GraphKey.Components(
            (GuardEdgeKey value) => new
            {
                value.Kind,
                value.Name,
            },
            parts => new GuardEdgeKey(parts.Kind, parts.Name));

        if (fixedInstance)
        {
            model.HasGraph<GuardFixedGraph>(Definition);
        }
        else if (named)
        {
            model.HasGraph<GuardNamedGraph>(Definition);
        }
        else
        {
            model.HasGraph<GuardSimpleGraph>(Definition);
            model.HasGraph<GuardOtherGraph>(Definition);
        }

        void Definition<TGraph>(
            GraphModelBuilder<TGraph> graph
        )
            where TGraph : GraphAccess
        {
            graph
                .IsUndirected()
                .AllowSelfEdges();

            if (named)
            {
                graph.IsMultigraph();
            }

            if (fixedInstance)
            {
                graph.FixedInstance(11L);
            }
            else
            {
                graph.Instances<GuardScope>(source => source.HasGraphKey(
                    scope,
                    row => new
                    {
                        Domain = (byte)4,
                        row.Tenant,
                        row.Graph,
                    }));
            }

            graph.HostNodes<GuardNode>(source =>
            {
                if (!fixedInstance)
                {
                    source.HasGraphKey(
                        scope,
                        row => new
                        {
                            Domain = (byte)4,
                            row.Tenant,
                            row.Graph,
                        });
                }

                source.HasNodeKey(
                    key,
                    row => new
                    {
                        Kind = (byte)7,
                        row.Name,
                    });

                if (fixedInstance)
                {
                    source.WhereSource(row => row.Enabled && row.Graph == 7 && row.Tenant == 1);
                }
                else if (nested)
                {
                    source.WhereSource(row => row.Enabled && row.Rules.Any(rule => rule.Enabled));
                }
                else
                {
                    source.WhereSource(row => row.Enabled);
                }
            });

            if (ambiguousNode)
            {
                graph.Nodes<GuardNode>(source => source
                    .HasGraphKey(
                        scope,
                        row => new
                        {
                            Domain = (byte)4,
                            row.Tenant,
                            row.Graph,
                        })
                    .HasNodeKey(
                        key,
                        row => new
                        {
                            Kind = (byte)7,
                            row.Name,
                        })
                    .WhereSource(row => row.Enabled));
            }

            if (family is not "same")
            {
                graph.HostNodes<GuardOtherNode>(source => source
                    .HasGraphKey(
                        scope,
                        row => new
                        {
                            Domain = (byte)4,
                            row.Tenant,
                            row.Graph,
                        })
                    .HasNodeKey(
                        key,
                        row => new
                        {
                            Kind = (byte)8,
                            row.Name,
                        })
                    .WhereSource(row => row.Enabled));
            }

            graph.Edges<GuardOriginalA>(source =>
            {
                if (!fixedInstance)
                {
                    source.HasGraphKey(
                        scope,
                        row => new
                        {
                            Domain = (byte)4,
                            row.Tenant,
                            row.Graph,
                        });
                }

                if (joined)
                {
                    if (family is "same")
                    {
                        source.HasSourceReference<GuardNode>(row => row.FromNode!);
                    }
                    else
                    {
                        source.HasSourceReference<GuardOtherNode>(row => row.OtherFromNode!);
                    }

                    if (family is "disjoint")
                    {
                        source.HasTargetReference<GuardOtherNode>(row => row.OtherToNode!);
                    }
                    else
                    {
                        source.HasTargetReference<GuardNode>(row => row.ToNode!);
                    }
                }
                else
                {
                    if (family is "same")
                    {
                        source.HasSource(
                            key,
                            row => new
                            {
                                Kind = (byte)7,
                                Name = row.From,
                            });
                    }
                    else
                    {
                        source.HasSource(
                            key,
                            row => new
                            {
                                Kind = (byte)8,
                                Name = row.From,
                            });
                    }

                    if (family is "disjoint")
                    {
                        source.HasTarget(
                            key,
                            row => new
                            {
                                Kind = (byte)8,
                                Name = row.To,
                            });
                    }
                    else
                    {
                        source.HasTarget(
                            key,
                            row => new
                            {
                                Kind = (byte)7,
                                Name = row.To,
                            });
                    }
                }

                if (named)
                {
                    source.HasEdgeKey(
                        edge,
                        row => new
                        {
                            Kind = (byte)9,
                            row.Name,
                        });
                }

                source.WhereSource(row => row.Enabled);
            });

            graph.Edges<GuardOriginalB>(source =>
            {
                if (!fixedInstance)
                {
                    source.HasGraphKey(
                        scope,
                        row => new
                        {
                            Domain = (byte)4,
                            row.Tenant,
                            row.Graph,
                        });
                }

                if (joined)
                {
                    source
                        .HasSourceReference<GuardNode>(row => row.FromNode!)
                        .HasTargetReference<GuardNode>(row => row.ToNode!);
                }
                else
                {
                    source
                        .HasSource(
                            key,
                            row => new
                            {
                                Kind = (byte)7,
                                Name = row.From,
                            })
                        .HasTarget(
                            key,
                            row => new
                            {
                                Kind = (byte)7,
                                Name = row.To,
                            });
                }

                if (named)
                {
                    source.HasEdgeKey(
                        edge,
                        row => new
                        {
                            Kind = (byte)9,
                            row.Name,
                        });
                }

                source.WhereSource(row => row.Enabled);
            });

            if (layout is not "none"
                && typeof(TGraph) != typeof(GuardOtherGraph))
            {
                graph.Adjacency(storage =>
                {
                    storage.ToTables("GuardAdj_");

                    if (layout is "nodes" or "both")
                    {
                        storage.CompactNodeReferences();
                    }

                    if (layout is "originals" or "both")
                    {
                        storage.CompactOriginalReferences();
                    }
                });
            }
        }
    }

    private static void Physical<TEntity>(
        ModelBuilder model,
        string table,
        bool joined,
        string family
    )
        where TEntity : class
    {
        var entity = model
            .Entity<TEntity>()
            .ToTable(table)
            .UseStorageEngine("InnoDB");

        entity.HasKey("Graph", "Tenant", "StorageId");
        entity.HasIndex("Graph", "Tenant", "Name");
        entity
            .Property<Guid>("StorageId")
            .HasConversion<string>()
            .HasColumnType("char(36)")
            .UseCollation("utf8mb4_bin")
            .ValueGeneratedNever();

        entity
            .Property<string>("Name")
            .HasMaxLength(80)
            .UseCollation("utf8mb4_unicode_ci");

        entity
            .Property<string>("From")
            .HasMaxLength(80)
            .UseCollation("utf8mb4_unicode_ci");

        entity
            .Property<string>("To")
            .HasMaxLength(80)
            .UseCollation("utf8mb4_unicode_ci");

        entity
            .Property<string>("Payload")
            .HasMaxLength(512);

        if (typeof(TEntity) == typeof(GuardOriginalA))
        {
            if (!joined
                || family is "same")
            {
                entity.Ignore("OtherFromNode");
            }

            if (!joined
                || family is not "disjoint")
            {
                entity.Ignore("OtherToNode");
            }

            if (joined && family is not "same")
            {
                entity.Ignore("FromNode");
            }

            if (joined && family is "disjoint")
            {
                entity.Ignore("ToNode");
            }
        }

        if (joined)
        {
            entity
                .Property<Guid>("FromStorageId")
                .HasConversion<string>()
                .HasColumnType("char(36)")
                .UseCollation("utf8mb4_bin");

            entity
                .Property<Guid>("ToStorageId")
                .HasConversion<string>()
                .HasColumnType("char(36)")
                .UseCollation("utf8mb4_bin");
        }
        else
        {
            entity.Ignore("FromStorageId");
            entity.Ignore("ToStorageId");
            entity.Ignore("FromNode");
            entity.Ignore("ToNode");
        }
    }

    /// <summary>Rejects any accidental native connection opening in the offline endpoint-population control.</summary>
    private sealed class GuardOfflineConnection : DbConnectionInterceptor
    {
        internal int OpeningAttempts { get; private set; }

        /// <inheritdoc />
        public override InterceptionResult ConnectionOpening(
            DbConnection connection,
            ConnectionEventData eventData,
            InterceptionResult result
        ) => throw Reject();

        /// <inheritdoc />
        public override ValueTask<InterceptionResult> ConnectionOpeningAsync(
            DbConnection connection,
            ConnectionEventData eventData,
            InterceptionResult result,
            CancellationToken cancellationToken = default
        ) => throw Reject();

        private InvalidOperationException Reject()
        {
            OpeningAttempts++;

            return new InvalidOperationException("The offline endpoint-population control attempted database IO.");
        }
    }

    private sealed record PlannedOperation(
        GraphBinding Binding,
        Func<MySqlGraphMutationScope, CancellationToken, ValueTask<MySqlGraphWriteProtection>> Protect
    );

    /// <summary>Fails exactly one real header INSERT at the selected command boundary.</summary>
    private sealed class HeaderInsertFault : DbCommandInterceptor
    {
        private readonly bool _afterDispatch;

        public HeaderInsertFault(
            bool afterDispatch
        )
        {
            _afterDispatch = afterDispatch;
        }

        internal Exception Failure { get; } = new InvalidOperationException("The owned header INSERT was interrupted.");
        internal bool Triggered { get; private set; }

        /// <inheritdoc />
        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default
        )
        {
            Trigger(command, after: false);

            return ValueTask.FromResult(result);
        }

        /// <inheritdoc />
        public override ValueTask<int> NonQueryExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            int result,
            CancellationToken cancellationToken = default
        )
        {
            Trigger(command, after: true);

            return ValueTask.FromResult(result);
        }

        private void Trigger(
            DbCommand command,
            bool after
        )
        {
            if (!Triggered
                && after == _afterDispatch
                && command.CommandText.StartsWith("INSERT INTO `GuardAdj_Scope`", StringComparison.Ordinal))
            {
                Triggered = true;

                throw Failure;
            }
        }
    }

    /// <summary>Retains all scope coordinates, including its virtual domain coordinate.</summary>
    /// <param name="Domain">The declared virtual scope kind.</param>
    /// <param name="Tenant">The actual Host tenant.</param>
    /// <param name="Graph">The local Host graph.</param>
    public readonly record struct GuardScopeKey(
        byte Domain,
        long Tenant,
        long Graph
    );

    /// <summary>Retains native string identity separately from its virtual resource kind.</summary>
    /// <param name="Kind">The declared virtual node kind.</param>
    /// <param name="Name">The complete native string identity.</param>
    public readonly record struct GuardNodeKey(
        byte Kind,
        string Name
    );

    /// <summary>Retains a complete logical multiedge identity independently of its original locator.</summary>
    /// <param name="Kind">The declared virtual edge namespace.</param>
    /// <param name="Name">The native logical identity.</param>
    public readonly record struct GuardEdgeKey(
        byte Kind,
        string Name
    );

    /// <summary>Provides a simple undirected test graph.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class GuardSimpleGraph : GraphAccess<GuardScopeKey, GuardNodeKey>;

    /// <summary>Provides an independently named undirected test multigraph.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class GuardNamedGraph : GraphAccess<GuardScopeKey, GuardNodeKey, GuardEdgeKey>;

    /// <summary>Uses the same context with an independent definition to detect cross-frame binding mistakes.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class GuardOtherGraph : GraphAccess<GuardScopeKey, GuardNodeKey>;

    /// <summary>Uses no physical graph-instance source or mapped physical scope.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class GuardFixedGraph : GraphAccess<long, GuardNodeKey>;

    /// <summary>Stores the Host's own scope and an independently observable transaction sentinel.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class GuardScope
    {
        /// <summary>Gets or sets the local graph.</summary>
        public long Graph { get; set; }

        /// <summary>Gets or sets the Host tenant.</summary>
        public long Tenant { get; set; }

        /// <summary>Gets or sets the Host-before-Graph sentinel.</summary>
        public long Sentinel { get; set; }
    }

    /// <summary>Stores a wide converted physical locator and native-collated canonical identity.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class GuardNode : INativeHostEntity
    {
        /// <summary>Records actual Host construction independently of scalar projections.</summary>
        public GuardNode()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the local graph.</summary>
        public long Graph { get; set; }

        /// <summary>Gets or sets the tenant.</summary>
        public long Tenant { get; set; }

        /// <summary>Gets or sets the actual converted physical primary-key component.</summary>
        public Guid StorageId { get; set; }

        /// <summary>Gets or sets the native-collated public identity.</summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>Gets or sets source participation.</summary>
        public bool Enabled { get; set; }

        /// <summary>Gets or sets the global soft-delete predicate value.</summary>
        public bool Deleted { get; set; }

        /// <summary>Gets or sets unindexed physical payload.</summary>
        public string Payload { get; set; } = string.Empty;

        /// <summary>Gets the independently changing navigation used only by a negative prerequisite case.</summary>
        public List<GuardRule> Rules { get; } = [];
    }

    /// <summary>Stores another resource family whose native identifiers deliberately coincide.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class GuardOtherNode : INativeHostEntity
    {
        /// <summary>Records actual Host construction.</summary>
        public GuardOtherNode()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the local graph.</summary>
        public long Graph { get; set; }

        /// <summary>Gets or sets the tenant.</summary>
        public long Tenant { get; set; }

        /// <summary>Gets or sets the coincident converted native physical identity.</summary>
        public Guid StorageId { get; set; }

        /// <summary>Gets or sets the coincident native-collated canonical identifier.</summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>Gets or sets current graph participation.</summary>
        public bool Enabled { get; set; }
    }

    /// <summary>Stores one independent participation dependency for an explicitly unsupported direct profile.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class GuardRule
    {
        /// <summary>Gets or sets the rule identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets rule participation.</summary>
        public bool Enabled { get; set; }
    }

    /// <summary>Stores the first actual physical original source.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class GuardOriginalA : INativeHostEntity
    {
        /// <summary>Records actual Host construction.</summary>
        public GuardOriginalA()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the local graph.</summary>
        public long Graph { get; set; }

        /// <summary>Gets or sets the tenant.</summary>
        public long Tenant { get; set; }

        /// <summary>Gets or sets the converted physical locator.</summary>
        public Guid StorageId { get; set; }

        /// <summary>Gets or sets an independent multigraph identity.</summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>Gets or sets the stored original source endpoint.</summary>
        public string From { get; set; } = string.Empty;

        /// <summary>Gets or sets the stored original target endpoint.</summary>
        public string To { get; set; } = string.Empty;

        /// <summary>Gets or sets the complete physical source FK coordinate in the joined profile.</summary>
        public Guid FromStorageId { get; set; }

        /// <summary>Gets or sets the complete physical target FK coordinate in the joined profile.</summary>
        public Guid ToStorageId { get; set; }

        /// <summary>Gets or sets the actual source principal in the joined profile.</summary>
        public GuardNode? FromNode { get; set; }

        /// <summary>Gets or sets the actual target principal in the joined profile.</summary>
        public GuardNode? ToNode { get; set; }

        /// <summary>Gets or sets an actually different source principal with coincident property names.</summary>
        public GuardOtherNode? OtherFromNode { get; set; }

        /// <summary>Gets or sets the other resource family's actual target principal.</summary>
        public GuardOtherNode? OtherToNode { get; set; }

        /// <summary>Gets or sets source participation.</summary>
        public bool Enabled { get; set; }

        /// <summary>Gets or sets the ordinary global predicate value.</summary>
        public bool Deleted { get; set; }

        /// <summary>Gets or sets physical payload outside the address index.</summary>
        public string Payload { get; set; } = string.Empty;
    }

    /// <summary>Stores a genuinely separate physical source sharing the same logical graph namespace.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class GuardOriginalB : INativeHostEntity
    {
        /// <summary>Records actual Host construction.</summary>
        public GuardOriginalB()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the local graph.</summary>
        public long Graph { get; set; }

        /// <summary>Gets or sets the tenant.</summary>
        public long Tenant { get; set; }

        /// <summary>Gets or sets the converted physical locator.</summary>
        public Guid StorageId { get; set; }

        /// <summary>Gets or sets an independent multigraph identity.</summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>Gets or sets the stored source endpoint.</summary>
        public string From { get; set; } = string.Empty;

        /// <summary>Gets or sets the stored target endpoint.</summary>
        public string To { get; set; } = string.Empty;

        /// <summary>Gets or sets the complete physical source FK coordinate in the joined profile.</summary>
        public Guid FromStorageId { get; set; }

        /// <summary>Gets or sets the complete physical target FK coordinate in the joined profile.</summary>
        public Guid ToStorageId { get; set; }

        /// <summary>Gets or sets the actual source principal in the joined profile.</summary>
        public GuardNode? FromNode { get; set; }

        /// <summary>Gets or sets the actual target principal in the joined profile.</summary>
        public GuardNode? ToNode { get; set; }

        /// <summary>Gets or sets source participation.</summary>
        public bool Enabled { get; set; }

        /// <summary>Gets or sets the global predicate value.</summary>
        public bool Deleted { get; set; }

        /// <summary>Gets or sets unindexed physical payload.</summary>
        public string Payload { get; set; } = string.Empty;
    }
}
