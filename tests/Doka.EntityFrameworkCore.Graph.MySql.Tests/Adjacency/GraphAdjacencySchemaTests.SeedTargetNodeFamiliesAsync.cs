namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphAdjacencySchemaTests
{
    /// <summary>Completes declared node aliases/families for this targeted known-population fixture only.</summary>
    private static async Task SeedTargetNodeFamiliesAsync(
        MySqlGraphWriteProtection protection,
        CancellationToken cancellationToken
    )
    {
        if (protection.Descriptor.Adjacency!.Tables.All(table => !(table.Role is GraphAdjacencyTableRole.CompactNode)))
        {
            return;
        }

        // WHY: Seed each declared node family in descriptor order for the target proof.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var sourceIndex = 0; sourceIndex < protection.Descriptor.Sources.Count; sourceIndex++)
        {
            var source = protection.Descriptor.Sources[sourceIndex];

            if (source.Kind is not GraphSourceKind.Node)
            {
                continue;
            }

            using var root = MySqlGraphWriterSourceQuery.BindScope(
                protection.Frame,
                source,
                protection.GraphKey,
                MySqlGraphWriterLock.Share);

            using var rows = await root.ReadAsync(protection.Frame.Execution, 8, cancellationToken);
            var batch = FixtureBatch(rows);
            var generation = FixtureTarget(protection);

            for (var rowIndex = 0; rowIndex < batch.Count; rowIndex++)
            {
                await MySqlGraphCompactReferences.ResolveNodeAsync(
                    protection,
                    generation,
                    source,
                    root,
                    batch[rowIndex],
                    cancellationToken);
            }
        }
    }

    private static GraphBinding CreateBinding(
        NativeContext host,
        bool named,
        ScopeKey? scope = null
    ) => named
        ? host
            .Graph<NamedStoreGraph>()
            .InGraph(scope ?? s_scope)
            .Mutations()
            .Binding
            .HostBinding
        : host
            .Graph<SimpleStoreGraph>()
            .InGraph(scope ?? s_scope)
            .Mutations()
            .Binding
            .HostBinding;

    private static async Task OpenAsync(
        NativeContext host,
        CancellationToken cancellationToken
    )
    {
        await host.Database.OpenConnectionAsync(cancellationToken);
        await MySqlTestSessionFacts.ApplySnapshotProfileAsync(host, false, cancellationToken);
    }

    private static string Table(
        NativeContext host,
        GraphModelDescriptor descriptor,
        GraphAdjacencyTableRole role
    )
    {
        var table = descriptor.Adjacency!.Tables.Single(table => table.Role == role);

        return host
            .GetService<ISqlGenerationHelper>()
            .DelimitIdentifier(table.TableName, table.Schema);
    }

    private static Task<long> CountAsync(
        NativeContext host,
        GraphModelDescriptor descriptor,
        GraphAdjacencyTableRole role,
        CancellationToken cancellationToken
    ) => ScalarAsync(
        host,
        $$"""SELECT COUNT(*) FROM {{Table(host, descriptor, role)}}""",
        cancellationToken);

    private static async Task<long> ScalarAsync(
        NativeContext host,
        string sql,
        CancellationToken cancellationToken
    )
    {
        await using var command = host
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = host.Database.CurrentTransaction?.GetDbTransaction();
        command.CommandText = sql;

        return Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken), CultureInfo.InvariantCulture);
    }

    private static async Task<List<ArcRow>> ReadArcsAsync(
        NativeContext host,
        GraphModelDescriptor descriptor,
        CancellationToken cancellationToken
    )
    {
        var adjacency = descriptor.Adjacency!;
        var arc = Table(
            host,
            descriptor,
            descriptor.IsMultigraph
                ? GraphAdjacencyTableRole.MultiArc
                : GraphAdjacencyTableRole.SimpleArc);

        var compact = adjacency.Tables.Any(table => table.Role is GraphAdjacencyTableRole.CompactNode);
        var sql = compact
            ? $$"""
            SELECT a.`Orientation`, f.`N1`, t.`N1`, a.`Kind` FROM {{arc}} a
            JOIN {{
                Table(host, descriptor, GraphAdjacencyTableRole.CompactNode)
            }} f ON f.`Node` = a.`FromNode` JOIN {{
                Table(host, descriptor, GraphAdjacencyTableRole.CompactNode)
            }} t ON t.`Node` = a.`ToNode`
            ORDER BY a.`Orientation`
            """
            : $$"""SELECT `Orientation`, `F1`, `T1`, `Kind` FROM {{arc}} ORDER BY `Orientation`""";

        await using var command = host
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = host.Database.CurrentTransaction?.GetDbTransaction();
        command.CommandText = sql;
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        List<ArcRow> rows = [];

        while (await reader.ReadAsync(cancellationToken))
        {
            rows.Add(new ArcRow(reader.GetByte(0), reader.GetString(1), reader.GetString(2), reader.GetByte(3)));
        }

        return rows;
    }
}
