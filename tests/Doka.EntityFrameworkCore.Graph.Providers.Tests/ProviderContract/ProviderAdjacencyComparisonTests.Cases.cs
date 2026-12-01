namespace Doka.Graph.Providers.Tests;

public sealed partial class ProviderAdjacencyComparisonTests
{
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

        List<string> result = [];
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
}
