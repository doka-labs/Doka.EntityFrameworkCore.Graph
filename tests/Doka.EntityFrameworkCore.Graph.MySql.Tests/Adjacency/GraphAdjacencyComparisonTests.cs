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

        model.HasGraph<GraphLocalEdgeMutationTests.LocalGraph>(graph
            => graph.Adjacency(adjacency => ConfigureAdjacency(adjacency, layout)));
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
    ) => new("subject-\u00E9-" + new string('x', 40) + index.ToString("D4", CultureInfo.InvariantCulture));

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
        [InstantHandle(RequireAwait = true)] Func<CancellationToken, Task<T>> operation,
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
        List<IndexColumn> result = [];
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
        List<TableStorage> result = [];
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

        List<(string Name, long Data, long Index)> tables = [];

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
        command.CommandText = MySqlExplainFacts.LinearJsonText(candidate.Sql);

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

        // WHY: The test compares the record by value equality, so Reachable is never read on its own.
        // ReSharper disable once NotAccessedPositionalProperty.Local
        bool Reachable,

        // WHY: The test compares the record by value equality, so ReverseReachable is never read on its own.
        // ReSharper disable once NotAccessedPositionalProperty.Local
        bool ReverseReachable,

        // WHY: The test compares the record by value equality, so Hops is never read on its own.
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
