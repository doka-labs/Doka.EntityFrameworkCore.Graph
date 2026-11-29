namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Compares complete public workloads without hardware-dependent performance assertions.</summary>
public sealed partial class GraphAdjacencyComparisonTests
{
    private static readonly string[] s_layouts = ["direct", "native", "nodes", "originals", "both"];
    private readonly ITestOutputHelper _output;
    private readonly GraphDatabaseFixture _servers;

    public GraphAdjacencyComparisonTests(
        GraphDatabaseFixture servers,
        ITestOutputHelper output
    )
    {
        _servers = servers;
        _output = output;
    }

    /// <summary>Gets reproducible direct and optional compact adjacency layouts on the selected engines.</summary>
    public static TheoryData<string, string, string> Cases
    {
        get
        {
            var cases = new TheoryData<string, string, string>();
            var targets = MariaDbTarget.Selected();

            // WHY: Preserve the selected native target list order when generating the fixture cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                foreach (var layout in s_layouts)
                {
                    cases.Add(targets[index].Alias, layout, "chain");
                    cases.Add(targets[index].Alias, layout, "diamond-cycle");
                }
            }

            return cases;
        }
    }

    /// <summary>Gets each storage layout independently of the diagnostic graph-shape variants.</summary>
    public static TheoryData<string, string> LockCases
    {
        get
        {
            var cases = new TheoryData<string, string>();
            var targets = MariaDbTarget.Selected();

            // WHY: Preserve the selected native target list order when generating the fixture cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                foreach (var layout in s_layouts)
                {
                    cases.Add(targets[index].Alias, layout);
                }
            }

            return cases;
        }
    }

    /// <summary>Compares broad converted Unicode keys while retaining narrow existing Host locators.</summary>
    [Theory(Explicit = true)]
    [Trait("Lane", "Comparison")]
    [MemberData(nameof(LockCases))]
    public async Task MeasureAsync_BroadNativeKeys_PreserveConversionAndReportCompleteLayoutCosts(
        string target,
        string layout
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var stages = new List<NativeOperationMeasurement>();
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            model =>
            {
                NativeGraphDefinitions.ConfigureConverted(model);

                if (layout is not "direct")
                {
                    model.HasGraph<NativeConvertedGraph>(graph => graph.Adjacency(adjacency =>
                        ConfigureAdjacency(adjacency, layout)));
                }
            },
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await context.Database.OpenConnectionAsync(cancellationToken);
        await MaintenanceFixture.ExecuteAsync(
            context,
            "INSERT INTO `NativeGraphs` (`Id`) VALUES (7)",
            cancellationToken);

        for (var index = 1; index <= 8; index++)
        {
            var key = WideKey(index)
                .Value;

            await context.Database.ExecuteSqlInterpolatedAsync(
                $"INSERT INTO `ConvertedNodes` (`GraphId`, `Id`) VALUES (7, {key})",
                cancellationToken);
        }

        for (var index = 1; index < 8; index++)
        {
            var key = WideKey(index)
                .Value;

            var next = WideKey(index + 1)
                .Value;

            await context.Database.ExecuteSqlInterpolatedAsync(
                $"INSERT INTO `ConvertedEdges` (`GraphId`, `From`, `To`) VALUES (7, {key}, {next})",
                cancellationToken);
        }

        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var graph = context
            .Graph<NativeConvertedGraph>()
            .InGraph(7L)
            .WithQueryOptions(new GraphQueryOptions { MaxExaminedTransitions = 10_000 });

        var configuredArc = GraphModelMapping
            .Get(context.Model, typeof(NativeConvertedGraph))
            .Adjacency
            ?.Tables
            .Single(table => table.Role is GraphAdjacencyTableRole.SimpleArc)
            .TableName;

        var first = WideKey(1);
        var last = WideKey(8);
        using var observation = database.Probe.Observe();

        // Act
        if (layout is not "direct")
        {
            await MeasureAsync(
                "initial-build",
                context,
                database,
                stages,
                async operationCancellationToken =>
                {
                    await graph.RebuildAsync(operationCancellationToken);
                    return true;
                },
                operationCancellationToken: cancellationToken);
        }

        var cold = await MeasureAsync(
            "cold-read",
            context,
            database,
            stages,
            operationCancellationToken => ReadAsync(graph, first, last, operationCancellationToken),
            operationCancellationToken: cancellationToken);

        var warm = await MeasureAsync(
            "warm-read",
            context,
            database,
            stages,
            operationCancellationToken => ReadAsync(graph, first, last, operationCancellationToken),
            operationCancellationToken: cancellationToken);

        var added = await MeasureAsync(
            "local-add",
            context,
            database,
            stages,
            operationCancellationToken => graph
                .Mutations()
                .AddEdgeAsync(first, last, operationCancellationToken),
            operationCancellationToken: cancellationToken);

        var shortcut = await MeasureAsync(
            "read-after-local-add",
            context,
            database,
            stages,
            operationCancellationToken => ReadAsync(graph, first, last, operationCancellationToken),
            operationCancellationToken: cancellationToken);

        var removed = await MeasureAsync(
            "local-remove",
            context,
            database,
            stages,
            operationCancellationToken => graph
                .Mutations()
                .Edge(first, last)
                .RemoveAsync(operationCancellationToken),
            operationCancellationToken: cancellationToken);

        var hostEdge = new NativeConvertedEdge
        {
            GraphId = 7,
            From = first,
            To = last,
        };

        context.Add(hostEdge);
        var hostAdded = await MeasureAsync(
            "host-insert",
            context,
            database,
            stages,
            operationCancellationToken =>

                // WHY: The awaited Host save and comparison callback finish before this test disposes the context.
                // ReSharper disable once AccessToDisposedClosure
                context.SaveGraphHostChangesAsync(
                    context.SaveChangesAsync,
                    operationCancellationToken),
            operationCancellationToken: cancellationToken);

        var hostShortcut = await MeasureAsync(
            "read-after-host-insert",
            context,
            database,
            stages,
            operationCancellationToken => ReadAsync(graph, first, last, operationCancellationToken),
            operationCancellationToken: cancellationToken);

        context.Remove(hostEdge);
        var hostRemoved = await MeasureAsync(
            "host-delete",
            context,
            database,
            stages,
            operationCancellationToken =>

                // WHY: The awaited Host save and comparison callback finish before this test disposes the context.
                // ReSharper disable once AccessToDisposedClosure
                context.SaveGraphHostChangesAsync(
                    context.SaveChangesAsync,
                    operationCancellationToken),
            operationCancellationToken: cancellationToken);

        context.ChangeTracker.Clear();

        if (layout is not "direct")
        {
            await MeasureAsync(
                "retained-generation-rebuild",
                context,
                database,
                stages,
                async operationCancellationToken =>
                {
                    await graph.RebuildAsync(operationCancellationToken);
                    return true;
                },
                operationCancellationToken: cancellationToken);
        }

        var final = await MeasureAsync(
            "final-read",
            context,
            database,
            stages,
            operationCancellationToken => ReadAsync(graph, first, last, operationCancellationToken),
            operationCancellationToken: cancellationToken);

        var commands = database.Probe.Commands;
        var storage = await StorageAsync(context, cancellationToken);
        var indexes = await IndexesAsync(context, cancellationToken);
        var plan = await ExplainCandidateAsync(context, commands, cancellationToken, "ConvertedEdges", configuredArc);
        await transaction.CommitAsync(cancellationToken);
        _output.WriteLine(
            "ADJACENCY_COMPARISON "
            + JsonSerializer.Serialize(
                new
                {
                    Target = target,
                    Server = database.ServerFacts.Version,
                    Layout = layout,
                    Shape = "wide-unicode-chain",
                    Nodes = 8,
                    OriginalEdges = 7,
                    KeyCharacters = first.Value.Length,
                    KeyUtf8Bytes = Encoding.UTF8.GetByteCount(first.Value),
                    Seed = "fixed-literal-v1",
                    Stages = stages,
                    Storage = storage,
                    Indexes = indexes,
                    CandidateExplain = plan,
                    ReadView = "Host RepeatableRead; one explicit Host commit",
                    ServerCounterBoundary =
                        "same-session deltas; Questions/wire bytes include the ending SHOW STATUS probe",
                    MeasurementLimit = "diagnostic observations; no speed, allocation or byte thresholds",
                }));

        // Assert
        Assert.Equal(new ReadResult(true, false, 7), cold);
        Assert.Equal(cold, warm);
        Assert.Equal(GraphAddOutcome.Added, added.Outcome);
        Assert.Equal(new ReadResult(true, false, 1), shortcut);
        Assert.Equal(GraphRemoveOutcome.Removed, removed.Outcome);
        Assert.Equal(1, hostAdded);
        Assert.Equal(shortcut, hostShortcut);
        Assert.Equal(1, hostRemoved);
        Assert.Equal(cold, final);
        Assert.NotNull(plan?.Plan);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Records actual native blocking of an unrelated original without asserting a speed threshold.</summary>
    [Theory(Explicit = true)]
    [Trait("Lane", "Comparison")]
    [MemberData(nameof(LockCases))]
    public async Task AddEdgeAsync_CompletedLocalWrite_ReportsItsUnrelatedHostRowLockFootprint(
        string target,
        string layout
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            model => Configure(model, layout),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using (var setup = database.CreateContext())
        {
            await setup.Database.OpenConnectionAsync(cancellationToken);
            await SeedAsync(setup, 16, Edges("chain"), cancellationToken);

            if (layout is not "direct")
            {
                await using var setupTransaction = await setup.Database.BeginTransactionAsync(cancellationToken);
                await setup
                    .Graph<GraphLocalEdgeMutationTests.LocalGraph>()
                    .InGraph(7L)
                    .RebuildAsync(cancellationToken);

                await setupTransaction.CommitAsync(cancellationToken);
            }
        }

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
        await host.Database.OpenConnectionAsync(cancellationToken);
        await writer.Database.OpenConnectionAsync(cancellationToken);
        await WriterReadBasisFixture.OpenOwnedSessionAsync(audit, WriterSnapshotProfile.Default, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        await using var competingTransaction = await writer.Database.BeginTransactionAsync(cancellationToken);
        var holder = ((MySqlConnection)host.Database.GetDbConnection()).ServerThread;
        var waiter = ((MySqlConnection)writer.Database.GetDbConnection()).ServerThread;
        using var watchdog = TestExecutionPolicy.CreateWatchdog(cancellationToken);

        // Act
        var receipt = await host
            .Graph<GraphLocalEdgeMutationTests.LocalGraph>()
            .InGraph(7L)
            .Mutations()
            .AddEdgeAsync(1L, 16L, cancellationToken);

        var pending = writer.Database.ExecuteSqlRawAsync(
            "UPDATE `NativeEdges` SET `Payload` = 'independent' WHERE `GraphId` = 7 AND `FromId` = 13",
            watchdog.Token);

        WriterLockWaitObservation? wait = null;
        Exception? failure = null;
        var affected = -1;

        try
        {
            while (!pending.IsCompleted)
            {
                watchdog.Token.ThrowIfCancellationRequested();
                wait = await WriterReadBasisFixture.ReadLockWaitAsync(audit, waiter, holder, watchdog.Token);

                if (wait is not null)
                {
                    break;
                }
            }
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        // WHY: Observe the real wait edge before releasing the holder. Cleanup uses an
        // independent token and joins the competitor so a failed diagnostic leaves no task behind.
        try
        {
            await transaction.RollbackAsync(CancellationToken.None);
        }
        catch (Exception cleanup)
        {
            failure = GraphReadCleanup.Combine(failure, cleanup);
        }

        try
        {
            affected = await pending;
        }
        catch (Exception primary)
        {
            failure = GraphReadCleanup.Combine(failure, primary);
        }

        GraphReadCleanup.Throw(failure);
        await competingTransaction.RollbackAsync(cancellationToken);
        _output.WriteLine(
            "ADJACENCY_LOCK_COMPARISON "
            + JsonSerializer.Serialize(
                new
                {
                    Target = target,
                    Layout = layout,
                    CompetingWrite = "unrelated original payload; no graph identity or endpoints changed",
                    NativeWaitObserved = wait is not null,
                    BlockingTable = wait?.Blocking.Table,
                    BlockingIndex = wait?.Blocking.Index,
                    RequestedTable = wait?.Requested.Table,
                    RequestedIndex = wait?.Requested.Index,
                    Limit = "one concrete native schedule; no inferred general lock-range or latency guarantee",
                }));

        // Assert
        Assert.Equal(GraphAddOutcome.Added, receipt.Outcome);
        Assert.Equal(1, affected);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, audit.NativeOpenReaders);
    }

    /// <summary>Records setup, reads, local writes, actual Host saves, rebuild and complete stored state.</summary>
    [Theory(Explicit = true)]
    [Trait("Lane", "Comparison")]
    [MemberData(nameof(Cases))]
    public async Task MeasureAsync_PublicWorkload_PreservesResultsAndReportsWholeLayoutCosts(
        string target,
        string layout,
        string shape
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var edges = Edges(shape);
        var nodes = shape is "chain"
            ? 16
            : 8;

        var expectedHops = shape is "chain"
            ? nodes - 1
            : 5;

        var stages = new List<NativeOperationMeasurement>();
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            model => Configure(model, layout),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await context.Database.OpenConnectionAsync(cancellationToken);
        await SeedAsync(context, nodes, edges, cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        // WHY: The same explicit transition budget selects the qualified workset reference on
        // both layouts; recursion versus workset cost must not be mislabeled an adjacency gain.
        var graph = context
            .Graph<GraphLocalEdgeMutationTests.LocalGraph>()
            .InGraph(7L)
            .WithQueryOptions(new GraphQueryOptions { MaxExaminedTransitions = 10_000 });

        var configuredArc = GraphModelMapping
            .Get(context.Model, typeof(GraphLocalEdgeMutationTests.LocalGraph))
            .Adjacency
            ?.Tables
            .Single(table => table.Role is GraphAdjacencyTableRole.SimpleArc)
            .TableName;

        using var observation = database.Probe.Observe();

        // Act
        if (layout is not "direct")
        {
            await MeasureAsync(
                "initial-build",
                context,
                database,
                stages,
                async operationCancellationToken =>
                {
                    await graph.RebuildAsync(operationCancellationToken);
                    return true;
                },
                operationCancellationToken: cancellationToken);
        }

        var cold = await MeasureAsync(
            "cold-read",
            context,
            database,
            stages,
            operationCancellationToken => ReadAsync(graph, nodes, operationCancellationToken),
            operationCancellationToken: cancellationToken);

        var warm = await MeasureAsync(
            "warm-read",
            context,
            database,
            stages,
            operationCancellationToken => ReadAsync(graph, nodes, operationCancellationToken),
            operationCancellationToken: cancellationToken);

        var added = await MeasureAsync(
            "local-add",
            context,
            database,
            stages,
            operationCancellationToken => graph
                .Mutations()
                .AddEdgeAsync(1L, nodes, operationCancellationToken),
            operationCancellationToken: cancellationToken);

        var shortcut = await MeasureAsync(
            "read-after-local-add",
            context,
            database,
            stages,
            operationCancellationToken => ReadAsync(graph, nodes, operationCancellationToken),
            operationCancellationToken: cancellationToken);

        var removed = await MeasureAsync(
            "local-remove",
            context,
            database,
            stages,
            operationCancellationToken => graph
                .Mutations()
                .Edge(1L, nodes)
                .RemoveAsync(operationCancellationToken),
            operationCancellationToken: cancellationToken);

        var hostEdge = new NativeEdge
        {
            GraphId = 7,
            FromId = 1,
            ToId = nodes,
            Enabled = true,
        };

        context.Add(hostEdge);
        var hostAdded = await MeasureAsync(
            "host-insert",
            context,
            database,
            stages,
            operationCancellationToken =>

                // WHY: The awaited Host save and comparison callback finish before this test disposes the context.
                // ReSharper disable once AccessToDisposedClosure
                context.SaveGraphHostChangesAsync(
                    context.SaveChangesAsync,
                    operationCancellationToken),
            operationCancellationToken: cancellationToken);

        var hostShortcut = await MeasureAsync(
            "read-after-host-insert",
            context,
            database,
            stages,
            operationCancellationToken => ReadAsync(graph, nodes, operationCancellationToken),
            operationCancellationToken: cancellationToken);

        hostEdge.FromId = nodes;
        hostEdge.ToId = 1;
        var hostUpdated = await MeasureAsync(
            "host-replace-endpoints",
            context,
            database,
            stages,
            operationCancellationToken =>

                // WHY: The awaited Host save and comparison callback finish before this test disposes the context.
                // ReSharper disable once AccessToDisposedClosure
                context.SaveGraphHostChangesAsync(
                    context.SaveChangesAsync,
                    operationCancellationToken),
            operationCancellationToken: cancellationToken);

        var reverse = await MeasureAsync(
            "read-after-host-update",
            context,
            database,
            stages,
            operationCancellationToken => graph.CanReachAsync(nodes, 1L, operationCancellationToken),
            operationCancellationToken: cancellationToken);

        context.Remove(hostEdge);
        var hostRemoved = await MeasureAsync(
            "host-delete",
            context,
            database,
            stages,
            operationCancellationToken =>

                // WHY: The awaited Host save and comparison callback finish before this test disposes the context.
                // ReSharper disable once AccessToDisposedClosure
                context.SaveGraphHostChangesAsync(
                    context.SaveChangesAsync,
                    operationCancellationToken),
            operationCancellationToken: cancellationToken);

        context.ChangeTracker.Clear();

        if (layout is not "direct")
        {
            await MeasureAsync(
                "retained-generation-rebuild",
                context,
                database,
                stages,
                async operationCancellationToken =>
                {
                    await graph.RebuildAsync(operationCancellationToken);
                    return true;
                },
                operationCancellationToken: cancellationToken);
        }

        var final = await MeasureAsync(
            "final-read",
            context,
            database,
            stages,
            operationCancellationToken => ReadAsync(graph, nodes, operationCancellationToken),
            operationCancellationToken: cancellationToken);

        var workloadCommands = database.Probe.Commands;
        var storage = await StorageAsync(context, cancellationToken);
        var indexes = await IndexesAsync(context, cancellationToken);
        var plan = await ExplainCandidateAsync(
            context,
            workloadCommands,
            cancellationToken,
            requiredArc: configuredArc);

        var openReaders = database.Probe.OpenReaders;
        await transaction.CommitAsync(cancellationToken);
        var originalRows = await context
            .Set<NativeEdge>()
            .AsNoTracking()
            .LongCountAsync(cancellationToken);

        _output.WriteLine(
            "ADJACENCY_COMPARISON "
            + JsonSerializer.Serialize(
                new
                {
                    Target = target,
                    Server = database.ServerFacts.Version,
                    Layout = layout,
                    Shape = shape,
                    Nodes = nodes,
                    OriginalEdges = edges.Length,
                    Seed = "fixed-literal-v1",
                    Stages = stages,
                    Storage = storage,
                    Indexes = indexes,
                    CandidateExplain = plan,
                    SchemaCommandCount = database.SchemaCommands.Count,
                    ReadView = "Host RepeatableRead; one explicit Host commit",
                    ServerCounterBoundary =
                        "same-session deltas; Questions/wire bytes include the ending SHOW STATUS probe",
                    MeasurementLimit = "diagnostic observations; no speed, allocation or byte thresholds",
                }));

        // Assert
        Assert.Equal(new ReadResult(true, false, expectedHops), cold);
        Assert.Equal(cold, warm);
        Assert.Equal(GraphAddOutcome.Added, added.Outcome);
        Assert.Equal(new ReadResult(true, false, 1), shortcut);
        Assert.Equal(GraphRemoveOutcome.Removed, removed.Outcome);
        Assert.Equal(1, hostAdded);
        Assert.True(hostEdge.StorageId > 0);
        Assert.Equal(shortcut, hostShortcut);
        Assert.Equal(1, hostUpdated);
        Assert.True(reverse);
        Assert.Equal(1, hostRemoved);
        Assert.Equal(cold, final);
        Assert.Equal(edges.LongLength, originalRows);
        Assert.Equal(0, openReaders);
        Assert.NotNull(plan?.Plan);
        Assert.All(
            stages.Where(stage => stage.Name.Contains("read", StringComparison.Ordinal)),
            stage =>
            {
                Assert.Equal(0, stage.HostConstructions);
                Assert.Equal(0, stage.HostMaterializations);
            });

        Assert.Equal(
            layout is not "direct",
            configuredArc is not null
            && workloadCommands.Any(command =>
                command.Kind == "reader" && command.Sql.Contains(configuredArc, StringComparison.Ordinal)));
    }

    private static void Configure(
        ModelBuilder model,
        string layout
    )
    {
        GraphLocalEdgeMutationTests.Configure(model);

        if (layout is "direct")
        {
            return;
        }

        model.HasGraph<GraphLocalEdgeMutationTests.LocalGraph>(graph => graph.Adjacency(adjacency =>
            ConfigureAdjacency(adjacency, layout)));
    }

    private static void ConfigureAdjacency(
        GraphAdjacencyBuilder adjacency,
        string layout
    )
    {
        adjacency.ToTables("CompareAdj");

        if (layout is "nodes" or "both")
        {
            adjacency.CompactNodeReferences();
        }

        if (layout is "originals" or "both")
        {
            adjacency.CompactOriginalReferences();
        }
    }

    private static NativeCode WideKey(
        int index
    ) => new(
        "subject-\u00E9-"
        + new string('x', 40)
        + index.ToString("D4", CultureInfo.InvariantCulture));

    private static (int From, int To)[] Edges(
        string shape
    )
    {
        if (shape is "diamond-cycle")
        {
            return [(1, 2), (1, 3), (2, 4), (3, 4), (3, 5), (4, 5), (5, 6), (6, 4), (6, 7), (7, 8)];
        }

        var edges = new (int From, int To)[15];

        for (var index = 0; index < edges.Length; index++)
        {
            edges[index] = (index + 1, index + 2);
        }

        return edges;
    }

    private static async Task SeedAsync(
        NativeContext context,
        int nodes,
        (int From, int To)[] edges,
        CancellationToken cancellationToken
    )
    {
        await MaintenanceFixture.ExecuteAsync(
            context,
            "INSERT INTO `NativeGraphs` (`Id`) VALUES (7)",
            cancellationToken);

        for (var index = 1; index <= nodes; index++)
        {
            await context.Database.ExecuteSqlInterpolatedAsync(
                $"INSERT INTO `NativeNodes` (`GraphId`, `Id`, `TenantId`, `Enabled`) VALUES (7, {index}, 0, 1)",
                cancellationToken);
        }

        for (var index = 0; index < edges.Length; index++)
        {
            await context.Database.ExecuteSqlInterpolatedAsync(
                $"INSERT INTO `NativeEdges` (`GraphId`, `FromId`, `ToId`) VALUES (7, {
                    edges[index].From}, {
                        edges[index].To})",
                cancellationToken);
        }
    }

    private static Task<ReadResult> ReadAsync(
        GraphScope<long, long, SimpleEdgeKey<long>> graph,
        int last,
        CancellationToken cancellationToken
    ) => ReadAsync(graph, 1L, last, cancellationToken);

    private static async Task<ReadResult> ReadAsync<TNodeKey>(
        GraphScope<long, TNodeKey, SimpleEdgeKey<TNodeKey>> graph,
        TNodeKey first,
        TNodeKey last,
        CancellationToken cancellationToken
    )
        where TNodeKey : notnull
    {
        var reachable = await graph.CanReachAsync(first, last, cancellationToken);
        var reverse = await graph.CanReachAsync(last, first, cancellationToken);
        var path = await graph
            .PathsBetween(first, last)
            .ShortestAsync(cancellationToken);

        return new ReadResult(reachable, reverse, path.Path?.Count);
    }

    private static Task<T> MeasureAsync<T>(
        string name,
        NativeContext context,
        NativeDatabase database,
        List<NativeOperationMeasurement> measurements,
        Func<CancellationToken, Task<T>> operation,
        CancellationToken operationCancellationToken
    ) => NativeOperationComparison.MeasureAsync(
        name,
        context,
        database,
        measurements,
        operation,
        operationCancellationToken: operationCancellationToken);

    private static async Task<IReadOnlyList<IndexColumn>> IndexesAsync(
        NativeContext context,
        CancellationToken cancellationToken
    )
    {
        var result = new List<IndexColumn>();
        await using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = context.Database.CurrentTransaction!.GetDbTransaction();
        command.CommandText = """
        SELECT TABLE_NAME, INDEX_NAME, SEQ_IN_INDEX, COLUMN_NAME, NON_UNIQUE, SUB_PART
        FROM information_schema.STATISTICS
        WHERE TABLE_SCHEMA = DATABASE()
        ORDER BY TABLE_NAME, INDEX_NAME, SEQ_IN_INDEX
        """;

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);

        while (await reader.ReadAsync(cancellationToken))
        {
            result.Add(
                new IndexColumn(
                    reader.GetString(0),
                    reader.GetString(1),
                    reader.GetInt32(2),
                    reader.GetString(3),
                    reader.GetInt32(4) == 0,
                    reader.IsDBNull(5)
                        ? null
                        : reader.GetInt64(5)));
        }

        return result.AsReadOnly();
    }

    private static async Task<IReadOnlyList<TableStorage>> StorageAsync(
        NativeContext context,
        CancellationToken cancellationToken
    )
    {
        var result = new List<TableStorage>();
        await using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = context.Database.CurrentTransaction!.GetDbTransaction();
        command.CommandText = """
        SELECT TABLE_NAME, COALESCE(DATA_LENGTH,0), COALESCE(INDEX_LENGTH,0)
        FROM information_schema.TABLES
        WHERE TABLE_SCHEMA = DATABASE()
        ORDER BY TABLE_NAME
        """;

        var tables = new List<(string Name, long Data, long Index)>();

        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                tables.Add(
                    (reader.GetString(0), Convert.ToInt64(reader.GetValue(1), CultureInfo.InvariantCulture),
                        Convert.ToInt64(reader.GetValue(2), CultureInfo.InvariantCulture)));
            }
        }

        // WHY: Count the native adjacency tables in the captured table-list order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < tables.Count; index++)
        {
            var table = tables[index];
            command.CommandText = $$"""
                SELECT COUNT(*)
                FROM `{{table.Name.Replace("`", "``", StringComparison.Ordinal)}}`
                """;

            var count = Convert.ToInt64(
                await command.ExecuteScalarAsync(cancellationToken),
                CultureInfo.InvariantCulture);

            result.Add(new TableStorage(table.Name, count, table.Data, table.Index));
        }

        return result.AsReadOnly();
    }

    private static async Task<CandidatePlan?> ExplainCandidateAsync(
        NativeContext context,
        IReadOnlyList<NativeCommandObservation> commands,
        CancellationToken cancellationToken,
        string originalTable = "NativeEdges",
        string? requiredArc = null
    )
    {
        NativeCommandObservation? candidate = null;

        // WHY: Scan the captured commands in recording order for the first explainable traversal query.
        // ReSharper disable once ForCanBeConvertedToForeach
        // ReSharper disable once LoopCanBeConvertedToQuery
        for (var index = 0; index < commands.Count; index++)
        {
            if (commands[index].Kind == "reader"
                && commands[index]
                    .Sql
                    .Contains($$"""`{{originalTable}}`""", StringComparison.Ordinal)
                && commands[index]
                    .Sql
                    .Contains("LIMIT", StringComparison.OrdinalIgnoreCase)
                && (requiredArc is null
                    || commands[index]
                        .Sql
                        .Contains($$"""`{{requiredArc}}`""", StringComparison.Ordinal))

                // WHY: Rebuild and write verification also read original/arc tables. Their
                // locking plans do not describe the ordinary traversal candidate query.
                && !commands[index]
                    .Sql
                    .Contains("LOCK IN SHARE MODE", StringComparison.OrdinalIgnoreCase)
                && !commands[index]
                    .Sql
                    .Contains("FOR UPDATE", StringComparison.OrdinalIgnoreCase)

                // WHY: The path cursor uses persistent source/arc tables. Workset frontier
                // tables are correctly dropped at operation end and cannot be explained later.
                && !commands[index]
                    .Sql
                    .Contains("doka_g_", StringComparison.OrdinalIgnoreCase))
            {
                candidate = commands[index];

                break;
            }
        }

        if (candidate is null)
        {
            return null;
        }

        await using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = context.Database.CurrentTransaction!.GetDbTransaction();
        command.CommandText = $$"""EXPLAIN FORMAT=JSON {{candidate.Sql}}""";

        // WHY: Replay the selected command parameters in their captured binding order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < candidate.Parameters.Count; index++)
        {
            var observed = candidate.Parameters[index];
            var parameter = command.CreateParameter();
            parameter.ParameterName = observed.Name;
            parameter.DbType = observed.DbType;
            parameter.Size = observed.Size;
            parameter.Value = observed.Value ?? DBNull.Value;
            command.Parameters.Add(parameter);
        }

        return new CandidatePlan(candidate.Sql, await command.ExecuteScalarAsync(cancellationToken) as string);
    }

    // WHY: The test compares this record by its value equality; its values are not read one by one.
    private sealed record ReadResult(

        // ReSharper disable once NotAccessedPositionalProperty.Local
        bool Reachable,

        // ReSharper disable once NotAccessedPositionalProperty.Local
        bool ReverseReachable,

        // ReSharper disable once NotAccessedPositionalProperty.Local
        int? Hops
    );

    // WHY: System.Text.Json reads these properties for the diagnostic report.
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed record CandidatePlan(
        string Sql,
        string? Plan
    );

    // WHY: System.Text.Json reads these properties for the diagnostic report.
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed record TableStorage(
        string Table,
        long ExactRows,
        long ReportedDataBytes,
        long ReportedIndexBytes
    );

    // WHY: System.Text.Json reads these properties for the diagnostic report.
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed record IndexColumn(
        string Table,
        string Index,
        int Position,
        string Column,
        bool Unique,
        long? PrefixLength
    );
}
