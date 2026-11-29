namespace Doka.Graph.Providers.Tests;

/// <summary>Compares complete direct/native/compact public workloads on the selected native engines.</summary>
public sealed partial class ProviderAdjacencyComparisonTests
{
    private readonly ProviderDatabaseFixture _fixture;
    private readonly ITestOutputHelper _output;

    public ProviderAdjacencyComparisonTests(
        ProviderDatabaseFixture fixture,
        ITestOutputHelper output
    )
    {
        _fixture = fixture;
        _output = output;
    }

    /// <summary>Uses the same broad physical keys and graph sizes for every selected representation.</summary>
    public static TheoryData<string, string, int> Cases
    {
        get
        {
            var cases = new TheoryData<string, string, int>();
            var targets = ProviderTarget.Selected();

            // WHY: Read the selected target list by index while expanding each target into layout cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var target = 0; target < targets.Count; target++)
            {
                foreach (var layout in new[]
                    {
                        "direct",
                        "native",
                        "nodes",
                        "originals",
                        "both",
                    })
                {
                    cases.Add(targets[target].Alias, layout, 16);
                    cases.Add(targets[target].Alias, layout, 48);
                }
            }

            return cases;
        }
    }

    /// <summary>Includes schema, source setup, builds, reads, both writers and every derived table/index.</summary>
    [Theory(Explicit = true)]
    [Trait("Lane", "Comparison")]
    [MemberData(nameof(Cases))]
    public async Task MeasureAsync_BroadPhysicalKeyLayouts_ReportTheSameCompletePublicWorkload(
        string target,
        string layout,
        int nodes
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);

        // WHY: Sharing the actual native connection includes raw Graph ADO commands which EF interceptors miss.
        await using var nativeCommands = await ProviderNativeCommandProbe.OpenAsync(database, cancellationToken);
        await using var host = database.CreateContext<ComparisonContext>(
            options => new ComparisonContext(
                new DbContextOptionsBuilder<ComparisonContext>(options)
                    .ReplaceService<IModelCacheKeyFactory, ComparisonModelKey>()
                    .AddInterceptors(ComparisonProbe.Shared)
                    .Options,
                layout),
            sharedConnection: nativeCommands.Connection);

        var nativeSetupStart = nativeCommands.Capture();
        await host.Database.EnsureCreatedAsync(cancellationToken);
        await host.Database.OpenConnectionAsync(cancellationToken);
        var schemaCommands = host.Commands.ToArray();
        var nativeSchema = nativeCommands
            .Capture()
            .Since(nativeSetupStart);

        var nativeSeedStart = nativeCommands.Capture();
        await SeedAsync(host, nodes, cancellationToken);
        var setupCommands = host.Commands.ToArray();
        var nativeSeed = nativeCommands
            .Capture()
            .Since(nativeSeedStart);

        var native = await database.ObserveAsync(cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        var graph = host
            .Graph<ComparisonGraph>()
            .InGraph(1L)
            .WithQueryOptions(new GraphQueryOptions { MaxExaminedTransitions = 100_000 });

        var stages = new List<Stage>();

        // Act
        if (layout is not "direct")
        {
            await MeasureAsync(
                "initial-build",
                host,
                nativeCommands,
                stages,
                async callbackCancellationToken =>
                {
                    await graph
                        .Maintenance()
                        .RebuildAsync(callbackCancellationToken);

                    return true;
                },
                cancellationToken
            );
        }

        var cold = await MeasureAsync(
            "cold-read",
            host,
            nativeCommands,
            stages,
            callbackCancellationToken => ReadAsync(graph, nodes, callbackCancellationToken),
            cancellationToken
        );

        var warm = await MeasureAsync(
            "warm-read",
            host,
            nativeCommands,
            stages,
            callbackCancellationToken => ReadAsync(graph, nodes, callbackCancellationToken),
            cancellationToken
        );

        var first = NodeKey(1);
        var last = NodeKey(nodes);
        var shortcutKey = OriginalKey(nodes + 1);
        var added = await MeasureAsync(
            "local-add",
            host,
            nativeCommands,
            stages,
            callbackCancellationToken => graph
                .Mutations()
                .AddNamedEdgeAsync(
                    shortcutKey,
                    new EdgeInput<string>(first, last),
                    callbackCancellationToken),
            cancellationToken
        );

        var shortcut = await MeasureAsync(
            "read-after-local-add",
            host,
            nativeCommands,
            stages,
            callbackCancellationToken => ReadAsync(graph, nodes, callbackCancellationToken),
            cancellationToken
        );

        var removed = await MeasureAsync(
            "local-remove",
            host,
            nativeCommands,
            stages,
            callbackCancellationToken => graph
                .Mutations()
                .Edge(shortcutKey)
                .RemoveAsync(callbackCancellationToken),
            cancellationToken
        );

        var hostOriginal = new ComparisonOriginal
        {
            Id = shortcutKey,
            Source = first,
            Target = last,
        };

        host.Add(hostOriginal);
        var hostAdded = await MeasureAsync(
            "host-add",
            host,
            nativeCommands,
            stages,
            callbackCancellationToken =>
                host.SaveGraphHostChangesAsync(host.SaveChangesAsync, callbackCancellationToken),
            cancellationToken);

        var hostShortcut = await MeasureAsync(
            "read-after-host-add",
            host,
            nativeCommands,
            stages,
            callbackCancellationToken => ReadAsync(graph, nodes, callbackCancellationToken),
            cancellationToken
        );

        host.Remove(hostOriginal);
        var hostRemoved = await MeasureAsync(
            "host-remove",
            host,
            nativeCommands,
            stages,
            callbackCancellationToken =>
                host.SaveGraphHostChangesAsync(host.SaveChangesAsync, callbackCancellationToken),
            cancellationToken);

        host.ChangeTracker.Clear();

        if (layout is not "direct")
        {
            await MeasureAsync(
                "retained-generation-rebuild",
                host,
                nativeCommands,
                stages,
                async callbackCancellationToken =>
                {
                    await graph
                        .Maintenance()
                        .RebuildAsync(callbackCancellationToken);

                    return true;
                },
                cancellationToken
            );
        }

        var final = await MeasureAsync(
            "final-read",
            host,
            nativeCommands,
            stages,
            callbackCancellationToken => ReadAsync(graph, nodes, callbackCancellationToken),
            cancellationToken
        );

        var tables = await TablesAsync(host, database.Target, cancellationToken);
        var indexes = await IndexesAsync(host, database.Target, cancellationToken);
        var nativeAllocation = await NativeAllocationAsync(host, database.Target, cancellationToken);
        var allCommands = host.Commands.ToArray();
        await transaction.CommitAsync(cancellationToken);
        _output.WriteLine(
            "PROVIDER_ADJACENCY_COMPARISON "
            + JsonSerializer.Serialize(
                new
                {
                    Target = target,
                    Native = native,
                    Layout = layout,
                    Nodes = nodes,
                    OriginalEdges = nodes - 1,
                    Seed = "portable-wide-physical-chain-v1",
                    PhysicalKeys = "full 136-character node and original key columns; no numeric locator",
                    SchemaCommandCount = schemaCommands.Length,
                    SeedCommandCount = setupCommands.Length - schemaCommands.Length,
                    NativeSchema = nativeSchema,
                    NativeSeed = nativeSeed,
                    Stages = stages,
                    Tables = tables,
                    Indexes = indexes,
                    NativeAllocation = nativeAllocation,
                    ReadView = ProviderTarget.MutationIsolation,
                    CommandBoundary =
                        "EF-observed fields exclude raw native commands; Native includes the shared connection",
                    MeasurementBoundary = "diagnostic only; no elapsed, allocation, RAM or throughput gates",
                }));

        // Assert
        Assert.True(cold.Reachable);
        Assert.False(cold.ReverseReachable);
        Assert.Equal(nodes - 1, cold.Reached);
        Assert.Equal(
            Enumerable
                .Range(1, nodes - 1)
                .Select(OriginalKey),
            cold.Originals);

        Assert.Equal(cold.Originals, warm.Originals);
        Assert.Equal(GraphAddOutcome.Added, added.Outcome);
        Assert.Equal([shortcutKey], shortcut.Originals);
        Assert.Equal(GraphRemoveOutcome.Removed, removed.Outcome);
        Assert.Equal(1, hostAdded);
        Assert.Equal(shortcut.Originals, hostShortcut.Originals);
        Assert.Equal(1, hostRemoved);
        Assert.Equal(cold.Originals, final.Originals);
        Assert.Equal(layout is "nodes" or "both", tables.Any(table => table.Table is "CompareAdjCompactNode"));
        Assert.Equal(
            layout is "originals" or "both",
            tables.Any(table => table.Table is "CompareAdjCompactOriginal"));

        Assert.Equal(
            layout is not "direct",
            allCommands.Any(command => command.Kind is "reader"
                && command.Sql.Contains("CompareAdjMultiArc", StringComparison.Ordinal)));

        Assert.Equal(
            (long)nodes - 1,
            tables.Single(table => table.Table is "CompareOriginals")
                .Rows);

        Assert.Equal(
            nodes,
            tables.Single(table => table.Table is "CompareNodes")
                .Rows);

        Assert.All(tables, table => Assert.False(string.IsNullOrWhiteSpace(table.Table)));

        if (database.Target.IsPostgres)
        {
            Assert.All(tables, table => Assert.False(string.IsNullOrWhiteSpace(table.Schema)));
        }

        if (database.Target.IsPostgres
            || database.Target.IsSqlite)
        {
            Assert.All(stages, stage => Assert.True(stage.Native.Starts > 0));
        }

        if (database.Target.IsPostgres)
        {
            Assert.All(
                stages,
                stage =>
                {
                    Assert.Equal(stage.Native.Starts, stage.Native.Stops);
                    Assert.Equal(0L, stage.Native.Failures);
                });
        }

        Assert.Empty(host.ChangeTracker.Entries());
    }

    private static async Task<ReadResult> ReadAsync(
        GraphScope<long, string, string> graph,
        int nodes,
        CancellationToken cancellationToken
    )
    {
        var reachable = await graph.CanReachAsync(NodeKey(1), NodeKey(nodes), cancellationToken);
        var reverse = await graph.CanReachAsync(NodeKey(nodes), NodeKey(1), cancellationToken);
        var path = await graph
            .PathsBetween(NodeKey(1), NodeKey(nodes))
            .ShortestAsync(cancellationToken);

        var reached = await graph
            .ReachableFrom(NodeKey(1))
            .LongCountAsync(cancellationToken);

        var originals = new string[path.Path?.Count ?? 0];

        for (var index = 0; index < originals.Length; index++)
        {
            originals[index] = path.Path![index].Edge.Key;
        }

        return new ReadResult(reachable, reverse, reached, originals);
    }

    private static async Task SeedAsync(
        ComparisonContext host,
        int nodes,
        CancellationToken cancellationToken
    )
    {
        var sql = host.GetService<ISqlGenerationHelper>();
        var nodeTable = sql.DelimitIdentifier("CompareNodes");
        var originalTable = sql.DelimitIdentifier("CompareOriginals");
        var id = sql.DelimitIdentifier("Id");
        var source = sql.DelimitIdentifier("Source");
        var target = sql.DelimitIdentifier("Target");

        // WHY: Only fixed fixture identifiers enter these provider-delimited templates. Every
        // actual node/original value is passed separately as an EF command parameter below.
        var insertNode = $$"""INSERT INTO {{nodeTable}} ({{id}}) VALUES ({0})""";
        var insertOriginal = $$"""
            INSERT INTO {{originalTable}} ({{id}},{{source}},{{target}})
            VALUES ({0},{1},{2})
            """;

        for (var index = 1; index <= nodes; index++)
        {
            await host.Database.ExecuteSqlRawAsync(
                insertNode,
                new object[] { NodeKey(index) },
                cancellationToken);
        }

        for (var index = 1; index < nodes; index++)
        {
            await host.Database.ExecuteSqlRawAsync(
                insertOriginal,
                new object[] { OriginalKey(index), NodeKey(index), NodeKey(index + 1) },
                cancellationToken);
        }
    }

    private static async Task<T> MeasureAsync<T>(
        string name,
        ComparisonContext host,
        ProviderNativeCommandProbe nativeCommands,
        List<Stage> stages,
        Func<CancellationToken, Task<T>> operation,
        CancellationToken cancellationToken
    )
    {
        var before = host.Commands.Count;
        var nativeBefore = nativeCommands.Capture();
        var result = await operation(cancellationToken);
        var native = nativeCommands
            .Capture()
            .Since(nativeBefore);

        var commands = host.Commands.ToArray();
        long parameters = 0;
        long sqlCharacters = 0;
        var locking = 0;

        for (var index = before; index < commands.Length; index++)
        {
            parameters += commands[index].Parameters;
            sqlCharacters += commands[index].Sql.Length;

            if (commands[index]
                    .Sql
                    .Contains("FOR UPDATE", StringComparison.OrdinalIgnoreCase)
                || commands[index]
                    .Sql
                    .Contains("UPDLOCK", StringComparison.OrdinalIgnoreCase))
            {
                locking++;
            }
        }

        stages.Add(new Stage(name, commands.Length - before, parameters, sqlCharacters, locking, native));

        return result;
    }

    private static async Task<TableFootprint[]> TablesAsync(
        ComparisonContext host,
        ProviderTarget target,
        CancellationToken cancellationToken
    )
    {
        var sql = host.GetService<ISqlGenerationHelper>();

        // WHY: Query carrier entity types can have no table mapping. Physical relational tables
        // preserve the actual schema and avoid treating those runtime types as native identifiers.
        var tables = host
            .Model
            .GetRelationalModel()
            .Tables
            .OrderBy(table => table.Schema, StringComparer.Ordinal)
            .ThenBy(table => table.Name, StringComparer.Ordinal)
            .ToArray();

        string? defaultSchema = null;

        if (target.IsPostgres
            && tables.Any(table => table.Schema is null))
        {
            await using var schemaCommand = host
                .Database
                .GetDbConnection()
                .CreateCommand();

            schemaCommand.Transaction = host.Database.CurrentTransaction!.GetDbTransaction();
            schemaCommand.CommandText = "SELECT current_schema()";
            defaultSchema = await schemaCommand.ExecuteScalarAsync(cancellationToken) as string
                ?? throw new InvalidOperationException("The native search path has no current diagnostic schema.");
        }

        var result = new TableFootprint[tables.Length];

        for (var index = 0; index < tables.Length; index++)
        {
            await using var command = host
                .Database
                .GetDbConnection()
                .CreateCommand();

            command.Transaction = host.Database.CurrentTransaction!.GetDbTransaction();
            var table = tables[index];
            var schema = table.Schema ?? defaultSchema;
            var address = sql.DelimitIdentifier(table.Name, schema);
            command.CommandText = $$"""SELECT COUNT(*) FROM {{address}}""";
            var rows = Convert.ToInt64(
                await command.ExecuteScalarAsync(cancellationToken),
                CultureInfo.InvariantCulture);

            long? dataBytes = null;
            long? indexBytes = null;

            if (target.IsPostgres)
            {
                command.CommandText = """
                SELECT pg_relation_size(CAST(@table AS regclass)),
                    pg_indexes_size(CAST(@table AS regclass))
                """;

                var parameter = command.CreateParameter();
                parameter.ParameterName = "table";
                parameter.Value = address;
                command.Parameters.Add(parameter);
                await using var reader = await command.ExecuteReaderAsync(cancellationToken);
                await reader.ReadAsync(cancellationToken);
                dataBytes = reader.GetInt64(0);
                indexBytes = reader.GetInt64(1);
            }

            result[index] = new TableFootprint(table.Name, schema, rows, dataBytes, indexBytes);
        }

        return result;
    }

    private static async Task<string[]> IndexesAsync(
        ComparisonContext host,
        ProviderTarget target,
        CancellationToken cancellationToken
    )
    {
        await using var command = host
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = host.Database.CurrentTransaction!.GetDbTransaction();
        command.CommandText = true switch
        {
            _ when target.IsPostgres =>
                "SELECT indexdef FROM pg_indexes WHERE schemaname = current_schema() ORDER BY tablename,indexname",
            _ when target.IsSqlite => """
            SELECT name || ': ' || COALESCE(sql, 'native automatic unique/primary index')
            FROM sqlite_master
            WHERE type = 'index'
            ORDER BY tbl_name,name
            """,
            _ => """
                SELECT t.name + ': ' + i.name + ': ' + c.name + ': ' + CAST(ic.key_ordinal AS
                varchar(12))
                FROM sys.tables AS t
                JOIN sys.indexes AS i ON i.object_id=t.object_id
                JOIN sys.index_columns AS ic ON ic.object_id=i.object_id AND
                ic.index_id=i.index_id
                JOIN sys.columns AS c ON c.object_id=ic.object_id AND c.column_id=ic.column_id
                ORDER BY t.name,i.name,ic.key_ordinal
                """,
        };

        var result = new List<string>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);

        while (await reader.ReadAsync(cancellationToken))
        {
            result.Add(reader.GetString(0));
        }

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        return result.ToArray();
    }

    private static async Task<object> NativeAllocationAsync(
        ComparisonContext host,
        ProviderTarget target,
        CancellationToken cancellationToken
    )
    {
        await using var command = host
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = host.Database.CurrentTransaction!.GetDbTransaction();

        if (target.IsSqlite)
        {
            command.CommandText = "PRAGMA page_count";
            var pages = Convert.ToInt64(
                await command.ExecuteScalarAsync(cancellationToken),
                CultureInfo.InvariantCulture);

            command.CommandText = "PRAGMA page_size";
            var size = Convert.ToInt64(
                await command.ExecuteScalarAsync(cancellationToken),
                CultureInfo.InvariantCulture);

            command.CommandText = "PRAGMA freelist_count";
            var free = Convert.ToInt64(
                await command.ExecuteScalarAsync(cancellationToken),
                CultureInfo.InvariantCulture);

            return new
            {
                DatabaseBytes = pages * size,
                FreeBytes = free * size,
                Boundary = "entire SQLite database; all original/derived tables and indexes included",
            };
        }

        command.CommandText = target.IsPostgres
            ? "SELECT pg_database_size(current_database())"
            : "SELECT SUM(CAST(size AS bigint)) * 8192 FROM sys.database_files WHERE type = 0";

        var bytes = Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken), CultureInfo.InvariantCulture);

        return new
        {
            DatabaseBytes = bytes,
            Boundary = "whole allocated native database, including native metadata",
        };
    }

    private static string NodeKey(
        int index
    ) => "node-r\u00e9sum\u00e9-"
        + new string('x', 112)
        + index.ToString("D4", CultureInfo.InvariantCulture);

    private static string OriginalKey(
        int index
    ) => "edge-r\u00e9sum\u00e9-"
        + new string('y', 112)
        + index.ToString("D4", CultureInfo.InvariantCulture);

    private sealed record ReadResult(
        bool Reachable,
        bool ReverseReachable,
        long Reached,
        string[] Originals
    );

    // WHY: System.Text.Json reads these properties for the diagnostic report.
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed record Stage(
        string Name,
        int Commands,
        long Parameters,
        long SqlCharacters,
        int LockingCommands,
        ProviderNativeCommandProbe.Sample Native
    );

    // WHY: System.Text.Json reads these properties for the diagnostic report.
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed record TableFootprint(
        string Table,
        string? Schema,
        long Rows,
        long? ReportedDataBytes,
        long? ReportedIndexBytes
    );

    private sealed record Command(
        string Kind,
        string Sql,
        int Parameters
    );

    private sealed class ComparisonContext
        : DbContext
    {
        public ComparisonContext(
            DbContextOptions<ComparisonContext> options,
            string layout
        )
            : base(options)
        {
            Layout = layout;
            Commands = new ConcurrentQueue<Command>();
        }

        internal string Layout { get; }
        internal ConcurrentQueue<Command> Commands { get; }

        protected override void OnModelCreating(
            ModelBuilder model
        )
        {
            var node = model
                .Entity<ComparisonNode>()
                .ToTable("CompareNodes");

            node.HasKey(row => row.Id);
            node
                .Property(row => row.Id)
                .HasMaxLength(136)
                .ValueGeneratedNever();

            var edge = model
                .Entity<ComparisonOriginal>()
                .ToTable("CompareOriginals");

            edge.HasKey(row => row.Id);
            edge
                .Property(row => row.Id)
                .HasMaxLength(136)
                .ValueGeneratedNever();

            edge
                .Property(row => row.Source)
                .HasMaxLength(136);

            edge
                .Property(row => row.Target)
                .HasMaxLength(136);

            if (Layout is "online-both-simple")
            {
                model.HasGraph<ComparisonSimpleGraph>(Definition);
            }
            else
            {
                model.HasGraph<ComparisonGraph>(Definition);
            }

            void Definition<TGraph>(
                GraphModelBuilder<TGraph> graph
            )
                where TGraph : GraphAccess
            {
                graph
                    .HasIdentity("providers.comparison-wide")
                    .FixedInstance(1L)
                    .IsDirected();

                if (typeof(TGraph) == typeof(ComparisonGraph))
                {
                    graph.IsMultigraph();
                }

                graph.Nodes<ComparisonNode>(source => source.HasNodeKey(row => row.Id));
                graph.Edges<ComparisonOriginal>(source =>
                {
                    source
                        .HasSource(row => row.Source)
                        .HasTarget(row => row.Target);

                    if (typeof(TGraph) == typeof(ComparisonGraph))
                    {
                        source.HasEdgeKey(row => row.Id);
                    }
                });

                if (Layout is not "direct")
                {
                    graph.Adjacency(adjacency =>
                    {
                        adjacency.ToTables("CompareAdj");

                        if (Layout is "online-both" or "online-both-simple")
                        {
                            adjacency.EnableOnlineRebuild();
                        }

                        if (Layout is "nodes" or "both" or "online-both" or "online-both-simple")
                        {
                            adjacency.CompactNodeReferences();
                        }

                        if (Layout is "originals" or "both" or "online-both" or "online-both-simple")
                        {
                            adjacency.CompactOriginalReferences();
                        }
                    });
                }
            }
        }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class ComparisonModelKey : IModelCacheKeyFactory
    {
        public object Create(
            DbContext context,
            bool designTime
        ) => context is ComparisonContext comparison
            ? (context.GetType(), comparison.Layout, designTime)
            : (context.GetType(), designTime);
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class ComparisonGraph : GraphAccess<long, string, string>;

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class ComparisonSimpleGraph : GraphAccess<long, string>;

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class ComparisonNode
    {
        public string Id { get; set; } = "";
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class ComparisonOriginal
    {
        public string Id { get; set; } = "";
        public string Source { get; set; } = "";
        public string Target { get; set; } = "";
    }

    private sealed class ComparisonProbe : DbCommandInterceptor
    {
        internal static ComparisonProbe Shared { get; } = new();

        public override ValueTask<InterceptionResult<DbDataReader>>
            ReaderExecutingAsync(
                DbCommand command,
                CommandEventData eventData,
                InterceptionResult<DbDataReader> result,
                CancellationToken cancellationToken = default
            )
        {
            Observe(command, eventData.Context, "reader");

            return ValueTask.FromResult(result);
        }

        public override ValueTask<InterceptionResult<int>>
            NonQueryExecutingAsync(
                DbCommand command,
                CommandEventData eventData,
                InterceptionResult<int> result,
                CancellationToken cancellationToken = default
            )
        {
            Observe(command, eventData.Context, "nonquery");

            return ValueTask.FromResult(result);
        }

        public override ValueTask<InterceptionResult<object>>
            ScalarExecutingAsync(
                DbCommand command,
                CommandEventData eventData,
                InterceptionResult<object> result,
                CancellationToken cancellationToken = default
            )
        {
            Observe(command, eventData.Context, "scalar");

            return ValueTask.FromResult(result);
        }

        private static void Observe(
            DbCommand command,
            DbContext? context,
            string kind
        )
        {
            if (context is ComparisonContext comparison)
            {
                // WHY: One static interceptor avoids a new singleton service-provider profile per case.
                // Observation state belongs to the actual executing context, not an ambient request cache.
                comparison.Commands.Enqueue(new Command(kind, command.CommandText, command.Parameters.Count));
            }
        }
    }
}
