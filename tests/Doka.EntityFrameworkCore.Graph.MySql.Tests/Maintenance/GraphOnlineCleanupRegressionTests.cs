namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Exercises destructive writers against actual partially deleted retired compact generations.</summary>
public sealed partial class GraphOnlineCleanupRegressionTests
{
    private readonly ITestOutputHelper _output;
    private readonly GraphDatabaseFixture _servers;

    public GraphOnlineCleanupRegressionTests(
        GraphDatabaseFixture servers,
        ITestOutputHelper output
    )
    {
        _servers = servers;
        _output = output;
    }

    /// <summary>Separates original-map restrictions, node-map restrictions and interrupted cleanup.</summary>
    public static TheoryData<string, string, string> Cases
    {
        get
        {
            var cases = new TheoryData<string, string, string>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var layout in new[] { "nodes", "originals", "both" })
                {
                    cases.Add(target.Alias, layout, "graph-detach-remaining");
                    cases.Add(target.Alias, layout, "host-delete-remaining");
                    cases.Add(target.Alias, layout, "host-delete-zero-owner");
                }

                cases.Add(target.Alias, "both", "rollback-cleanup");
                cases.Add(target.Alias, "both", "cancel-cleanup");
            }

            return cases;
        }
    }

    private async Task<NativeDatabase> CreateAsync(
        string target,
        string layout,
        CancellationToken cancellationToken
    )
    {
        var database = await MaintenanceFixture.CreateAsync(
            _servers,
            target,
            layout,
            true,
            cancellationToken,
            online: true);

        await using var host = database.CreateContext();
        await host.Database.OpenConnectionAsync(cancellationToken);

        for (var index = 1; index <= 73; index++)
        {
            var node = (1000 + index).ToString("x32", CultureInfo.InvariantCulture);
            var name = "chain-" + index.ToString("D3", CultureInfo.InvariantCulture);
            await host.Database.ExecuteSqlInterpolatedAsync(
                $"""
                INSERT INTO `MaintNodes` (`StorageId`,`GraphId`,`Id`,`Enabled`,`Payload`)
                VALUES (UNHEX({node}),7,{name},1,'ok')
                """,
                cancellationToken);

            if (index < 73)
            {
                var original = (2000 + index).ToString("x32", CultureInfo.InvariantCulture);
                var next = "chain-" + (index + 1).ToString("D3", CultureInfo.InvariantCulture);
                await host.Database.ExecuteSqlInterpolatedAsync(
                    $"""
                    INSERT INTO `MaintOriginals` (`StorageId`,`GraphId`,`From`,`To`,`Kind`,`Enabled`)
                    VALUES (UNHEX({original}),7,{name},{next},'D',1)
                    """,
                    cancellationToken);
            }
        }

        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        await Scope(host)
            .Maintenance()
            .RebuildAsync(cancellationToken);

        await transaction.CommitAsync(cancellationToken);

        return database;
    }

    private static GraphScope<long, string, Guid> Scope(
        NativeContext host
    ) => host
        .Graph<MaintenanceFixture.NamedGraph>()
        .InGraph(7L);

    private static async Task<Control> ReadControlAsync(
        NativeContext host,
        string from,
        CancellationToken cancellationToken
    )
    {
        var descriptor = GraphModelMapping.Get(host.Model, typeof(MaintenanceFixture.NamedGraph))
            .Adjacency!;

        IEntityType Entity(
            GraphAdjacencyTableRole role
        ) => host.Model.FindEntityType(
            descriptor.Tables.Single(table => table.Role == role)
                .EntityName)!;

        var owner = Entity(GraphAdjacencyTableRole.MultiOwner);
        var arc = Entity(GraphAdjacencyTableRole.MultiArc);
        var original = host.Model.FindEntityType(typeof(MaintenanceFixture.Original))!;
        var map = descriptor.Tables.Any(table => table.Role is GraphAdjacencyTableRole.CompactOriginal)
            ? Entity(GraphAdjacencyTableRole.CompactOriginal)
            : null;

        var arcs = await CountAsync(
            map is null
                ? [arc, owner, original]
                : [arc, owner, map, original],
            operationCancellationToken: cancellationToken);

        var owners = await CountAsync(
            map is null
                ? [owner, original]
                : [owner, map, original],
            operationCancellationToken: cancellationToken);

        long retired = 0;

        // WHY: Read each retired native table count before adding it to the shared cleanup total.
        // ReSharper disable once LoopCanBeConvertedToQuery
        foreach (var table in descriptor.Tables.Where(table => table.Role is not GraphAdjacencyTableRole.Scope))
        {
            retired += await MaintenanceFixture.ScalarAsync(
                host,
                $$"""
                SELECT COUNT(*) FROM `{{table.TableName}}`
                WHERE `S0` = 7 AND `Generation` <> (SELECT `ActiveGeneration` FROM `Maint_Scope`
                WHERE `S0`=7)
                """,
                cancellationToken);
        }

        var phase = await MaintenanceFixture.ScalarAsync(
            host,
            "SELECT `OnlinePhase` FROM `Maint_Scope` WHERE `S0`=7",
            cancellationToken);

        return new Control(arcs, owners, retired, (byte)phase);

        async Task<long> CountAsync(
            IEntityType[] path,
            CancellationToken operationCancellationToken
        )
        {
            var relation = OriginalRelation(host, path, "a");
            var text = $$"""
                SELECT COUNT(*) {{relation.From}}
                WHERE {{relation.Predicate}} AND {{relation.HostAlias}}.`From`=@source
                """;

            await using var command = host
                .Database
                .GetDbConnection()
                .CreateCommand();

            command.CommandText = text;
            command.Parameters.Add(new MySqlParameter("source", from));

            return Convert.ToInt64(
                await command.ExecuteScalarAsync(operationCancellationToken),
                CultureInfo.InvariantCulture);
        }
    }

    /// <summary>Selects a remaining arc or owner-only dependency using the actual native delete result.</summary>
    private static async Task<string> SelectRetiredSourceAsync(
        NativeContext host,
        bool ownerOnly,
        bool excludeAnchor,
        CancellationToken cancellationToken
    )
    {
        var descriptor = GraphModelMapping.Get(host.Model, typeof(MaintenanceFixture.NamedGraph))
            .Adjacency!;

        IEntityType Entity(
            GraphAdjacencyTableRole role
        ) => host.Model.FindEntityType(
            descriptor.Tables.Single(table => table.Role == role)
                .EntityName)!;

        var owner = Entity(GraphAdjacencyTableRole.MultiOwner);
        var arc = Entity(GraphAdjacencyTableRole.MultiArc);
        var original = host.Model.FindEntityType(typeof(MaintenanceFixture.Original))!;
        var map = descriptor.Tables.Any(table => table.Role is GraphAdjacencyTableRole.CompactOriginal)
            ? Entity(GraphAdjacencyTableRole.CompactOriginal)
            : null;

        var owners = OriginalRelation(
            host,
            map is null
                ? [owner, original]
                : [owner, map, original],
            "ow");

        var arcs = OriginalRelation(
            host,
            map is null
                ? [arc, owner, original]
                : [arc, owner, map, original],
            "ar");

        var sql = host.GetService<ISqlGenerationHelper>();
        var store = StoreObjectIdentifier.Table(original.GetTableName()!, original.GetSchema());
        var key = original.FindPrimaryKey()!.Properties;
        var identity = new string[key.Count];

        for (var index = 0; index < identity.Length; index++)
        {
            var column = sql.DelimitIdentifier(
                key[index]
                    .GetColumnName(store)!);

            identity[index] = $$"""{{owners.HostAlias}}.{{column}}={{arcs.HostAlias}}.{{column}}""";
        }

        // WHY: LIMIT cleanup may choose a different native access plan. Select the observed FK
        // condition using full original identity, rather than guessing which 64 arcs disappeared.
        var source = $$"""{{owners.HostAlias}}.`From`""";
        var exists = $$"""
            EXISTS (SELECT 1 {{arcs.From}} WHERE {{arcs.Predicate}} AND {{string.Join(" AND ", identity)}})
            """;

        await using var command = host
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.CommandText = $$"""
            SELECT {{source}} {{owners.From}}
            WHERE {{owners.Predicate}} AND {{source}} LIKE 'chain-%' AND
            {{(ownerOnly ? "NOT " : "")}}{{exists}}{{
                (excludeAnchor
                    ? $$""" AND {{source}} <> 'chain-001'"""
                    : "")
            }} ORDER BY {{source}} LIMIT 1
            """;

        return await command.ExecuteScalarAsync(cancellationToken) as string
            ?? throw new InvalidOperationException("The actual retired FK dependency selection returned no case.");
    }

    /// <summary>Follows the installed role-to-original foreign keys with all native identity components.</summary>
    private static OriginalJoin OriginalRelation(
        NativeContext host,
        IEntityType[] path,
        string prefix
    )
    {
        var sql = host.GetService<ISqlGenerationHelper>();
        var first = prefix + "0";
        var text = $$"""
            FROM {{sql.DelimitIdentifier(path[0].GetTableName()!)}} {{first}}
            """;

        for (var index = 1; index < path.Length; index++)
        {
            var foreign = path[index - 1]
                .GetForeignKeys()
                .Single(key => key.PrincipalEntityType == path[index]);

            var childStore = StoreObjectIdentifier.Table(
                path[index - 1]
                    .GetTableName()!,
                path[index - 1]
                    .GetSchema());

            var parentStore = StoreObjectIdentifier.Table(
                path[index]
                    .GetTableName()!,
                path[index]
                    .GetSchema());

            var left = prefix + (index - 1).ToString(CultureInfo.InvariantCulture);
            var right = prefix + index.ToString(CultureInfo.InvariantCulture);
            var equality = new string[foreign.Properties.Count];

            for (var component = 0; component < equality.Length; component++)
            {
                equality[component] = $$"""
                    {{left}}.{{
                        sql.DelimitIdentifier(
                            foreign
                                .Properties[component]
                                .GetColumnName(childStore)!)
                    }}={{right}}.{{
                        sql.DelimitIdentifier(
                            foreign
                                .PrincipalKey
                                .Properties[component]
                                .GetColumnName(parentStore)!)
                    }}
                    """;
            }

            text += $$"""
                 JOIN {{sql.DelimitIdentifier(path[index].GetTableName()!)}} {{right}} ON
                {{string.Join(" AND ", equality)}}
                """;
        }

        return new OriginalJoin(
            text,
            $$"""
            {{first}}.`S0`=7 AND {{first}}.`Generation` <> (SELECT `ActiveGeneration` FROM `Maint_Scope`
            WHERE `S0`=7)
            """,
            prefix + (path.Length - 1).ToString(CultureInfo.InvariantCulture));
    }

    private sealed record OriginalJoin(
        string From,
        string Predicate,
        string HostAlias
    );

    private sealed record Control(
        long Arcs,
        long Owners,
        long RetiredRows,
        byte Phase
    );
}
