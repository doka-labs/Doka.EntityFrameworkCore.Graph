namespace Doka.Graph.Providers.Tests;

public sealed partial class ProviderOnlineRebuildTests
{
    private static readonly string[] s_expectedProviderOnlineRebuildCleanup1 =
        ["ActiveGeneration", "OnlinePhase", "OnlineRevision"];

    /// <summary>Creates independently interrupted bounded cleanup cases on every selected provider.</summary>
    public static TheoryData<string, string> CleanupInterruptions
    {
        get
        {
            var cases = new TheoryData<string, string>();

            var targets = ProviderTarget.Selected();

            // WHY: Keep the selected IReadOnlyList indexed while expanding its targets into theory cases in selection
            // order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                var target = targets[index];

                cases.Add(target.Alias, "rollback");
                cases.Add(target.Alias, "cancel");
                cases.Add(target.Alias, "lost-response");
            }

            return cases;
        }
    }

    private static async Task<CleanupState> CleanupStateAsync(
        ProviderDatabase database,
        CancellationToken cancellationToken,
        bool compact = false
    )
    {
        await using var host = CleanupContext(database, compact);
        await host.Database.OpenConnectionAsync(cancellationToken);
        var sql = host.GetService<ISqlGenerationHelper>();
        var tables = CleanupTables(host);
        var scope = tables.Single(table => table.Name == "OnlineAdjacencyScope");
        var scopeName = sql.DelimitIdentifier(scope.Name, scope.Schema);
        await using var command = host
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.CommandText = $$"""
            SELECT {{
                string.Join(
                    ",",
                    s_expectedProviderOnlineRebuildCleanup1
                        .Select(sql.DelimitIdentifier))
            }}
            FROM {{scopeName}}
            """;

        ulong active;
        byte phase;
        ulong revision;

        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            if (!await reader.ReadAsync(cancellationToken))
            {
                throw new InvalidOperationException("The seeded cleanup scope must have one durable owner.");
            }

            active = Convert.ToUInt64(reader.GetValue(0), CultureInfo.InvariantCulture);
            phase = Convert.ToByte(reader.GetValue(1), CultureInfo.InvariantCulture);
            revision = Convert.ToUInt64(reader.GetValue(2), CultureInfo.InvariantCulture);
        }

        long rows = 0;

        foreach (var table in tables)
        {
            if (ReferenceEquals(table, scope))
            {
                continue;
            }

            command.CommandText = $$"""
                SELECT COUNT(*)
                FROM {{sql.DelimitIdentifier(table.Name, table.Schema)}}
                WHERE {{sql.DelimitIdentifier("Generation")}} <> (SELECT {{sql.DelimitIdentifier("ActiveGeneration")}}
                FROM {{scopeName}})
                """;

            rows += Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken), CultureInfo.InvariantCulture);
        }

        return new CleanupState(active, phase, revision, rows);
    }

    /// <summary>Selects an actual remaining retired dependency rather than assuming allocator order.</summary>
    private static async Task<long> RetiredCompactEndpointAsync(
        OnlineContext host,
        CancellationToken cancellationToken
    )
    {
        var sql = host.GetService<ISqlGenerationHelper>();
        var tables = CleanupTables(host);
        var map = tables.Single(table => table.Name == "OnlineAdjacencyCompactNode");
        var arc = tables.Single(table => table.Name == "OnlineAdjacencyMultiArc");
        var scope = tables.Single(table => table.Name == "OnlineAdjacencyScope");

        string Map(
            string column
        ) => $$"""m.{{sql.DelimitIdentifier(column)}}""";

        string Arc(
            string column
        ) => $$"""a.{{sql.DelimitIdentifier(column)}}""";

        await using var command = host
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.CommandText = $$"""
            SELECT MIN({{Map("N0")}})
            FROM {{sql.DelimitIdentifier(map.Name, map.Schema)}} m
            INNER JOIN {{sql.DelimitIdentifier(arc.Name, arc.Schema)}} a
            ON {{Map("Generation")}} = {{Arc("Generation")}}
            AND ({{Map("Node")}} = {{Arc("FromNode")}} OR {{Map("Node")}} = {{Arc("ToNode")}})
            WHERE {{Map("Generation")}} <> (SELECT {{sql.DelimitIdentifier("ActiveGeneration")}}
            FROM {{sql.DelimitIdentifier(scope.Name, scope.Schema)}})
            """;

        var actual = await command.ExecuteScalarAsync(cancellationToken);

        if (actual is null or DBNull)
        {
            throw new InvalidOperationException("The bounded first batch must leave a real compact arc dependency.");
        }

        return Convert.ToInt64(actual, CultureInfo.InvariantCulture);
    }

    /// <summary>Uses actual physical EF tables belonging to this fixture's explicit adjacency prefix.</summary>
    private static ITable[] CleanupTables(
        OnlineContext host
    ) => host
        .Model
        .GetRelationalModel()
        .Tables
        .Where(table => table.Name.StartsWith("OnlineAdjacency", StringComparison.Ordinal))

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        .ToArray();

    /// <summary>Rejects a fixture that did not install both intended private map relationships.</summary>
    private static void RequireCompactCleanupTables(
        OnlineContext host
    )
    {
        var tables = CleanupTables(host);

        if (tables.All(table => table.Name != "OnlineAdjacencyCompactNode")
            || tables.All(table => table.Name != "OnlineAdjacencyCompactOriginal"))
        {
            throw new InvalidOperationException("The compact cleanup fixture must install both actual EF map tables.");
        }
    }

    private sealed record CleanupState(
        ulong Active,
        byte Phase,
        ulong Revision,
        long RetiredRows
    );
}
