using Doka.Graph.Testing;

namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Runs the shared large-graph public workload on actual selected MariaDB and MySQL servers.</summary>
[Collection(GraphScalabilityIsolation.Name)]
public sealed class GraphScalabilityTests
{
    private static readonly string[] s_expectedStringNeighborContinuedNeighborFirst =
        new[] { "neighbor-continued", "neighbor-first" };

    private static readonly long[] s_expectedLong1L = new[] { 1L };
    private readonly GraphDatabaseFixture _fixture;
    private readonly ITestOutputHelper _output;

    public GraphScalabilityTests(
        GraphDatabaseFixture fixture,
        ITestOutputHelper output
    )
    {
        _fixture = fixture;
        _output = output;
    }

    /// <summary>Produces actual native plans independently of the measured scalability workload.</summary>
    public static TheoryData<string, bool> ExplainCases
    {
        get
        {
            var cases = new TheoryData<string, bool>();
            var targets = MariaDbTarget.Selected();

            for (var index = 0; index < targets.Count; index++)
            {
                cases.Add(targets[index].Alias, false);
                cases.Add(targets[index].Alias, true);
            }

            return cases;
        }
    }

    /// <summary>Preserves the same populations and layouts on both database families.</summary>
    public static TheoryData<string, bool, int> Cases
    {
        get
        {
            var cases = new TheoryData<string, bool, int>();
            var targets = MariaDbTarget.Selected();

            for (var index = 0; index < targets.Count; index++)
            {
                cases.Add(targets[index].Alias, false, 10_000);
                cases.Add(targets[index].Alias, true, 10_000);
                cases.Add(targets[index].Alias, false, 100_000);
                cases.Add(targets[index].Alias, true, 100_000);
            }

            return cases;
        }
    }

    /// <summary>A Host-supplied reader cannot certify the native named-original index.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task NamedOriginalIndexRequiresTheGenuineCatalogReader(
        string target
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model =>
            {
                GraphScalabilityWorkload.Configure(model, adjacency: true);
                model
                    .Entity<GraphScaleInstance>()
                    .UseStorageEngine("InnoDB");

                model
                    .Entity<GraphScaleNode>()
                    .UseStorageEngine("InnoDB");

                model
                    .Entity<GraphScaleEdge>()
                    .UseStorageEngine("InnoDB");
            },
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: token);

        var interceptor = new SuppressedIndexInventory();
        await using var host = database.CreateContext(interceptor: interceptor);
        await host.Database.OpenConnectionAsync(token);
        await GraphScalabilityWorkload.SeedAsync(host, 2, postgres: false, token);
        await using var transaction = await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, token);
        var graph = host
            .Graph<GraphScalabilityAccess>()
            .InGraph(1L)
            .Structural();

        await graph
            .Maintenance()
            .RebuildAsync(token);

        interceptor.Enabled = true;

        // Act
        var failure = await Record.ExceptionAsync(() => graph
            .IncomingNeighborsOf(3L)
            .LongCountAsync(token));

        // Assert
        Assert.True(interceptor.Observed);
        Assert.Equal(
            GraphQueryFailureReason.QualificationUndetermined,
            Assert.IsType<GraphQueryException>(failure)
                .Reason);

        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Explains first and continued source batches while their actual frontier still exists.</summary>
    [Theory(Explicit = true)]
    [Trait("Lane", "Load")]
    [MemberData(nameof(ExplainCases))]
    public async Task NeighborScanReportsNativeFirstAndContinuedBatchPlans(
        string target,
        bool adjacency
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model =>
            {
                GraphScalabilityWorkload.Configure(model, adjacency);
                model
                    .Entity<GraphScaleInstance>()
                    .UseStorageEngine("InnoDB");

                model
                    .Entity<GraphScaleNode>()
                    .UseStorageEngine("InnoDB");

                model
                    .Entity<GraphScaleEdge>()
                    .UseStorageEngine("InnoDB");
            },
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: token);

        var capture = false;
        var explain = NativeSourceExplainObserver.Create(command =>
        {
            if (!capture
                || !command
                    .CommandText
                    .TrimStart()
                    .StartsWith("SELECT ", StringComparison.OrdinalIgnoreCase)
                || !command.CommandText.Contains("`ScaleEdges`", StringComparison.Ordinal)
                || !command.CommandText.Contains("`ScaleNodes`", StringComparison.Ordinal)
                || !command.CommandText.Contains("`Sequence`", StringComparison.Ordinal))
            {
                return null;
            }

            for (var index = 0; index < command.Parameters.Count; index++)
            {
                if (command.Parameters[index].Value is long value
                    && value > 128)
                {
                    return "neighbor-continued";
                }
            }

            return "neighbor-first";
        });

        await using var host = database.CreateContext(interceptor: explain);
        await host.Database.OpenConnectionAsync(token);
        await GraphScalabilityWorkload.SeedAsync(host, 10_000, postgres: false, token);
        await using var transaction = await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, token);
        var graph = host
            .Graph<GraphScalabilityAccess>()
            .InGraph(1L)
            .Structural();

        if (adjacency)
        {
            await graph
                .Maintenance()
                .RebuildAsync(token);
        }

        capture = true;

        // Act
        long count;

        try
        {
            count = await graph
                .IncomingNeighborsOf(5L)
                .LongCountAsync(token);
        }
        catch
        {
            EmitPlans();

            throw;
        }

        var plans = explain.Diagnostics;
        EmitPlans();

        // Assert
        Assert.Equal(9_998L, count);
        Assert.Equal(
            s_expectedStringNeighborContinuedNeighborFirst,
            plans
                .Select(plan => plan.Shape)
                .OrderBy(shape => shape, StringComparer.Ordinal));

        Assert.All(
            plans,
            plan =>
            {
                Assert.NotNull(plan.Json);
                Assert.Null(plan.NativeError);
                Assert.Null(plan.DiagnosticError);

                if (adjacency)
                {
                    Assert.Matches(@"SELECT COUNT\(\*\)\s+FROM \(\s+SELECT", plan.Sql);
                    Assert.Matches(@"SELECT COUNT\(\*\)\s+FROM `ScaleAdjMultiOwner`", plan.Sql);
                    Assert.Contains(
                        "FROM `ScaleAdjMultiArc` FORCE INDEX (`PRIMARY`)",
                        plan.Sql,
                        StringComparison.Ordinal);
                }
            });

        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.OpenReaders);

        void EmitPlans()
        {
            try
            {
                _output.WriteLine(
                    "GRAPH_SCALABILITY_PLAN "
                    + JsonSerializer.Serialize(
                        new
                        {
                            Target = target,
                            Layout = adjacency
                                ? "adjacency"
                                : "direct",
                            Edges = 10_000,
                            Plans = explain.Diagnostics,
                            MeasurementBoundary = "dedicated diagnostic rerun; "
                                + "EXPLAIN commands are absent from measured workloads",
                        }));
            }
            catch (Exception)
            {
                // WHY: Diagnostic output must never replace the original native execution failure.
            }
        }
    }

    /// <summary>Exercises complete frontier continuation across several bounded original batches.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task FrontierContinuationKeepsLaterOriginsWithSmallerOriginalIds(
        string target
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model =>
            {
                GraphScalabilityWorkload.Configure(model, adjacency: true);
                model
                    .Entity<GraphScaleInstance>()
                    .UseStorageEngine("InnoDB");

                model
                    .Entity<GraphScaleNode>()
                    .UseStorageEngine("InnoDB");

                model
                    .Entity<GraphScaleEdge>()
                    .UseStorageEngine("InnoDB");
            },
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: token);

        await using var host = database.CreateContext();
        await host.Database.OpenConnectionAsync(token);
        await using var transaction = await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, token);
        await GraphAdjacencyReadRegressionScenario.PrepareContinuationAsync(
            host,
            adjacency: true,
            token);

        var graph = host
            .Graph<GraphScalabilityAccess>()
            .InGraph(1L)
            .Structural();

        // Act
        var pairs = await graph
            .ConnectionsFrom(node => node.Key == 1L || node.Key == 2L)
            .ToListAsync(token);

        // Assert
        GraphAdjacencyReadRegressionScenario.AssertContinuation(pairs);
        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>A matching arc key never replaces the selected original's authoritative participation.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task DirectArcKeyCorrelationRetainsTheCompleteOriginalOwnerWitness(
        string target
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigureOwnerWitness,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: token);

        await using var host = database.CreateContext();
        await host.Database.OpenConnectionAsync(token);
        await using var transaction = await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, token);
        var before = await GraphAdjacencyReadRegressionScenario.PrepareAsync(host, token);

        // Act
        var result = await GraphAdjacencyReadRegressionScenario.CorruptAndReadAsync(host, token);

        // Assert
        Assert.Equal(s_expectedLong1L, before);
        Assert.Equal(1, result.Changed);
        Assert.Equal(0, result.AfterCount);
        Assert.False(result.IsValid);
        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Records actual same-session work for reads and both original-write entry points.</summary>
    [Theory(Explicit = true)]
    [Trait("Lane", "Load")]
    [MemberData(nameof(Cases))]
    public async Task LargeGraphReportsNativeReadLocalMutationAndHostSave(
        string target,
        bool adjacency,
        int edges
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model =>
            {
                GraphScalabilityWorkload.Configure(model, adjacency);
                model
                    .Entity<GraphScaleInstance>()
                    .UseStorageEngine("InnoDB");

                model
                    .Entity<GraphScaleNode>()
                    .UseStorageEngine("InnoDB");

                model
                    .Entity<GraphScaleEdge>()
                    .UseStorageEngine("InnoDB");
            },
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: token);

        await using var host = database.CreateContext();

        await host.Database.OpenConnectionAsync(token);
        var beforeSeed = await SnapshotAsync(host, token);
        var stages = new List<GraphScaleStage>();
        var compilationStages = new List<CompilationStage>();

        // Act
        await GraphScalabilityWorkload.SeedAsync(host, edges, postgres: false, token);
        var afterSeed = await SnapshotAsync(host, token);
        var seedNative = afterSeed.ToDictionary(
            item => item.Key,
            item => item.Value - beforeSeed[item.Key],
            StringComparer.Ordinal);

        // WHY: The native fixture already owns the singleton compiler observer. Reuse its
        // registered database attribution instead of adding a second EF service-provider profile.
        using var compilationObservation = database.Probe.Observe();
        var completedCompilations = database.Probe.QueryCompilations;
        GraphScaleOutcome result;

        try
        {
            result = await GraphScalabilityWorkload.ExecuteAsync(
                host,
                edges,
                adjacency,
                IsolationLevel.RepeatableRead,
                cancellation => SnapshotAsync(host, cancellation),
                stages,
                token,
                stage =>
                {
                    var compiled = database.Probe.QueryCompilations;
                    compilationStages.Add(
                        new CompilationStage(
                            stage.Name,
                            compiled - completedCompilations));

                    completedCompilations = compiled;
                    _output.WriteLine("GRAPH_SCALABILITY_STAGE " + JsonSerializer.Serialize(stage));
                });
        }
        catch
        {
            try
            {
                _output.WriteLine(
                    "GRAPH_SCALABILITY_FAILED "
                    + JsonSerializer.Serialize(
                        new
                        {
                            Target = target,
                            Layout = adjacency
                                ? "adjacency"
                                : "direct",
                            Edges = edges,
                            CompletedStages = stages,
                            EfQueryCompilations = compilationStages,
                        }));

                var commands = database.Probe.Commands;

                for (var index = commands.Count - 1; index >= 0; index--)
                {
                    var command = commands[index];

                    if (command.Kind == "reader"
                        && command.Sql.Contains("ScaleEdges", StringComparison.Ordinal)
                        && command.Sql.Contains("ScaleNodes", StringComparison.Ordinal))
                    {
                        _output.WriteLine("GRAPH_SCALABILITY_FAILED_SQL " + command.Sql);

                        break;
                    }
                }
            }
            catch (Exception)
            {
                // WHY: A diagnostic sink must not replace the original native execution failure.
            }

            throw;
        }

        _output.WriteLine(
            "GRAPH_SCALABILITY "
            + JsonSerializer.Serialize(
                new
                {
                    Target = target,
                    Layout = adjacency
                        ? "adjacency"
                        : "direct",
                    Edges = edges,
                    Nodes = edges + 4,
                    Shape = "same-instance foreground chain and high-degree membership star",
                    SeedNative = seedNative,
                    Stages = stages,
                    EfQueryCompilations = compilationStages,
                    EfQueryCompilationBoundary = "after authoritative seed and before execution through successive "
                        + "completed-stage callbacks; compilation counts are diagnostic, not an allocation attribution",
                    Result = result,
                    ReadWarmthBoundary = "cold-read is the first workload read after model/schema/seed/rebuild; "
                        + "it is not a cold process, EF model or server buffer cache",
                    ObservationBoundary = "same native session; status deltas include the ending SHOW probe",
                }));

        // Assert
        GraphScalabilityScenario.AssertOutcome(result, edges);
        Assert.All(stages, stage => Assert.True(stage.Native["Questions"] > 0));
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Empty(host.ChangeTracker.Entries());
    }

    private static void ConfigureOwnerWitness(
        ModelBuilder model
    )
    {
        GraphAdjacencyReadRegressionScenario.Configure(model);
        model
            .Entity<GraphScaleInstance>()
            .UseStorageEngine("InnoDB");

        model
            .Entity<GraphScaleNode>()
            .UseStorageEngine("InnoDB");

        model
            .Entity<GraphOwnerWitnessOriginal>()
            .UseStorageEngine("InnoDB");
    }

    private static async Task<IReadOnlyDictionary<string, long>> SnapshotAsync(
        DbContext host,
        CancellationToken token
    )
    {
        var values = new Dictionary<string, long>(StringComparer.Ordinal);
        await using var command = host
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = host.Database.CurrentTransaction?.GetDbTransaction();
        command.CommandText = "SHOW SESSION STATUS WHERE Variable_name IN ('Questions','Com_select',"
            + "'Com_insert','Com_update','Com_delete','Com_stmt_execute','Com_stmt_prepare','Com_stmt_close',"
            + "'Com_create_table','Com_drop_table','Handler_read_key','Handler_read_next','Handler_read_rnd_next',"
            + "'Created_tmp_tables','Created_tmp_disk_tables','Bytes_sent','Bytes_received','Rows_read','Rows_sent')";

        await using var reader = await command.ExecuteReaderAsync(token);

        while (await reader.ReadAsync(token))
        {
            values.Add(reader.GetString(0), long.Parse(reader.GetString(1), CultureInfo.InvariantCulture));
        }

        return values;
    }

    /// <summary>Describes completed-stage compiler callbacks without retaining queries or context state.</summary>
    private sealed record CompilationStage(
        string StageName,
        long Compilations
    );

    /// <summary>Supplies an explicitly nongenuine reader only for the selected fixture catalog inventory.</summary>
    private sealed class SuppressedIndexInventory : DbCommandInterceptor
    {
        internal bool Enabled { get; set; }
        internal bool Observed { get; private set; }

        /// <inheritdoc />
        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken
        )
        {
            if (Enabled && command.CommandText.Contains("FROM information_schema.STATISTICS", StringComparison.Ordinal))
            {
                Observed = true;

                return ValueTask.FromResult(
                    InterceptionResult<DbDataReader>.SuppressWithResult(
                        new DataTableReader(new DataTable())));
            }

            return ValueTask.FromResult(result);
        }
    }
}
