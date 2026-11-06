namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Exercises destructive writers against actual partially deleted retired compact generations.</summary>
public sealed class GraphOnlineCleanupRegressionTests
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

            foreach (var target in MariaDbTarget.Selected())
            {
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

    /// <summary>Preserves strict active coverage while retired FK dependants are withdrawn or recovered.</summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task DestructiveWritersAndInterruptedCleanupPreserveActiveAndRetiredFKBoundaries(
        string target,
        string layout,
        string scenario
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, layout, token);
        await using var caller = database.CreateContext();
        await caller.Database.OpenConnectionAsync(token);
        using var forward = CancellationTokenSource.CreateLinkedTokenSource(token);
        var cleanups = 0;
        var rollbackRows = -1L;
        var source = "unselected-cleanup-control";
        Control? control = null;
        var liveWrite = false;

        // Act
        var failure = await Record.ExceptionAsync(() => Scope(caller)
            .Maintenance()
            .RebuildOnlineAsync(
                async (phase, cancellation) =>
                {
                    if (phase.Kind is GraphRebuildPhaseKind.Cleanup)
                    {
                        cleanups++;
                    }

                    await using (var host = database.CreateContext())
                    await using (var transaction = await host.Database.BeginTransactionAsync(
                        phase.RequiredIsolation,
                        cancellation))
                    {
                        await phase.ExecuteAsync(Scope(host), cancellation);

                        if (scenario is "rollback-cleanup"
                            && cleanups == 2)
                        {
                            await transaction.RollbackAsync(cancellation);

                            return;
                        }

                        await transaction.CommitAsync(cancellation);
                    }

                    if (phase.Kind is not GraphRebuildPhaseKind.Cleanup
                        || cleanups != 1)
                    {
                        return;
                    }

                    source = await SelectRetiredSourceAsync(
                        caller,
                        scenario is "host-delete-zero-owner",
                        scenario is "graph-detach-remaining",
                        cancellation);

                    control = await ReadControlAsync(caller, source, cancellation);
                    _output.WriteLine(
                        "ONLINE_CLEANUP_RETIRED_CONTROL "
                        + JsonSerializer.Serialize(
                            new
                            {
                                Target = target,
                                Layout = layout,
                                Scenario = scenario,
                                Source = source,
                                Facts = control,
                            }));

                    if (control.Phase != (byte)GraphOnlineRebuildStage.Cleaning
                        || control.RetiredRows <= 64
                        || control.Owners == 0
                        || (scenario is "host-delete-zero-owner"
                            ? control.Arcs != 0
                            : control.Arcs == 0))
                    {
                        throw new InvalidOperationException(
                            "The native control did not establish its retired FK case.");
                    }

                    await using var writer = database.CreateContext();
                    await using var write = await writer.Database.BeginTransactionAsync(
                        IsolationLevel.RepeatableRead,
                        cancellation);

                    if (scenario is "graph-detach-remaining")
                    {
                        await Scope(writer)
                            .Mutations()
                            .Node(source)
                            .DetachAsync(cancellation);
                    }
                    else if (scenario is "host-delete-remaining" or "host-delete-zero-owner")
                    {
                        var original = await writer
                            .Set<MaintenanceFixture.Original>()
                            .SingleAsync(
                                row =>
                                    row.GraphId == 7 && row.From == source,
                                cancellation);

                        writer.Remove(original);
                        await writer.SaveGraphHostChangesAsync(writer.SaveChangesAsync, cancellation);
                    }
                    else
                    {
                        writer.Add(
                            new MaintenanceFixture.Node
                            {
                                StorageId = new Guid("ffffffff-ffff-ffff-ffff-ffffffffffff"),
                                GraphId = 7,
                                Id = "during-cleanup",
                                Enabled = true,
                                Payload = "ok",
                            });

                        await writer.SaveGraphHostChangesAsync(writer.SaveChangesAsync, cancellation);
                    }

                    liveWrite = await Scope(writer)
                        .CanReachAsync("first", "second", cancellation);

                    await write.CommitAsync(cancellation);

                    if (scenario is "cancel-cleanup")
                    {
                        await forward.CancelAsync();
                    }
                },
                forward.Token));

        var before = await Scope(caller)
            .Maintenance()
            .InspectOnlineRebuildAsync(token);

        if (scenario is "rollback-cleanup")
        {
            rollbackRows = (await ReadControlAsync(caller, source, token)).RetiredRows;
        }

        await using var recovery = database.CreateContext();
        var recoveryCalls = 0;
        var recovered = await Scope(recovery)
            .Maintenance()
            .RecoverOnlineRebuildAsync(
                async (phase, cancellation) =>
                {
                    recoveryCalls++;
                    await using var host = database.CreateContext();
                    await using var transaction = await host.Database.BeginTransactionAsync(
                        phase.RequiredIsolation,
                        cancellation);

                    await phase.ExecuteAsync(Scope(host), cancellation);
                    await transaction.CommitAsync(cancellation);
                },
                token);

        var remaining = await ReadControlAsync(caller, source, token);
        await using var inspection = await caller.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, token);
        var validation = await Scope(caller)
            .Maintenance()
            .ValidateAsync(token);

        var reachable = await Scope(caller)
            .CanReachAsync("first", "second", token);

        var chain = await Scope(caller)
            .CanReachAsync("chain-001", "chain-073", token);

        // Assert
        if (scenario is not ("rollback-cleanup" or "cancel-cleanup"))
        {
            Assert.Null(failure);
        }

        Assert.NotNull(control);
        Assert.True(liveWrite);
        Assert.True(reachable);
        Assert.True(validation.IsValid);
        Assert.Equal(0L, remaining.RetiredRows);
        Assert.Equal(GraphRecoveryRequirement.NotRequired, recovered.Recovery);
        Assert.Equal(GraphRebuildActivationState.ReplacementActive, recovered.Activation);
        Assert.Equal(0, database.Probe.OpenReaders);

        if (scenario is "rollback-cleanup" or "cancel-cleanup")
        {
            Assert.NotNull(failure);
            Assert.Equal(GraphRecoveryRequirement.Required, before.Recovery);
            Assert.Equal(GraphRebuildPhaseKind.Cleanup, before.RequiredPhase);
            Assert.True(recoveryCalls > 1);
            Assert.True(chain);

            if (scenario is "rollback-cleanup")
            {
                Assert.IsType<InvalidOperationException>(failure);
                Assert.Equal(control.RetiredRows, rollbackRows);
            }
            else
            {
                Assert.IsAssignableFrom<OperationCanceledException>(failure);
            }
        }
        else
        {
            Assert.False(chain);
            Assert.True(cleanups > 1);
        }
    }

    private async Task<NativeDatabase> CreateAsync(
        string target,
        string layout,
        CancellationToken token
    )
    {
        var database = await MaintenanceFixture.CreateAsync(_servers, target, layout, true, token, online: true);
        await using var host = database.CreateContext();
        await host.Database.OpenConnectionAsync(token);

        for (var index = 1; index <= 73; index++)
        {
            var node = (1000 + index).ToString("x32", CultureInfo.InvariantCulture);
            var name = "chain-" + index.ToString("D3", CultureInfo.InvariantCulture);
            await host.Database.ExecuteSqlInterpolatedAsync(
                $"""
                 INSERT INTO `MaintNodes` (`StorageId`,`GraphId`,`Id`,`Enabled`,`Payload`)
                 VALUES (UNHEX({node}),7,{name},1,'ok')
                 """,
                token);

            if (index < 73)
            {
                var original = (2000 + index).ToString("x32", CultureInfo.InvariantCulture);
                var next = "chain-" + (index + 1).ToString("D3", CultureInfo.InvariantCulture);
                await host.Database.ExecuteSqlInterpolatedAsync(
                    $"""
                     INSERT INTO `MaintOriginals` (`StorageId`,`GraphId`,`From`,`To`,`Kind`,`Enabled`)
                     VALUES (UNHEX({original}),7,{name},{next},'D',1)
                     """,
                    token);
            }
        }

        await using var transaction = await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, token);
        await Scope(host)
            .Maintenance()
            .RebuildAsync(token);

        await transaction.CommitAsync(token);

        return database;
    }

    private static GraphScope<long, string, Guid> Scope(
        NativeContext host
    ) =>
        host
            .Graph<MaintenanceFixture.NamedGraph>()
            .InGraph(7L);

    private static async Task<Control> ReadControlAsync(
        NativeContext host,
        string from,
        CancellationToken token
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
            operationToken: token);

        var owners = await CountAsync(
            map is null
                ? [owner, original]
                : [owner, map, original],
            operationToken: token);

        long retired = 0;

        foreach (var table in descriptor.Tables.Where(table => table.Role is not GraphAdjacencyTableRole.Scope))
        {
            retired += await MaintenanceFixture.ScalarAsync(
                host,
                "SELECT COUNT(*) FROM `"
                + table.TableName
                + "` WHERE `S0` = 7 AND `Generation` <> (SELECT `ActiveGeneration` FROM `Maint_Scope` WHERE `S0`=7)",
                token);
        }

        var phase = await MaintenanceFixture.ScalarAsync(
            host,
            "SELECT `OnlinePhase` FROM `Maint_Scope` WHERE `S0`=7",
            token);

        return new Control(arcs, owners, retired, (byte)phase);

        async Task<long> CountAsync(
            IEntityType[] path,
            CancellationToken operationToken
        )
        {
            var relation = OriginalRelation(host, path, "a");
            var text = "SELECT COUNT(*) "
                + relation.From
                + " WHERE "
                + relation.Predicate
                + " AND "
                + relation.HostAlias
                + ".`From`=@source";

            await using var command = host
                .Database
                .GetDbConnection()
                .CreateCommand();

            command.CommandText = text;
            command.Parameters.Add(new MySqlParameter("source", from));

            return Convert.ToInt64(await command.ExecuteScalarAsync(operationToken), CultureInfo.InvariantCulture);
        }
    }

    /// <summary>Selects a remaining arc or owner-only dependency using the actual native delete result.</summary>
    private static async Task<string> SelectRetiredSourceAsync(
        NativeContext host,
        bool ownerOnly,
        bool excludeAnchor,
        CancellationToken token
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

            identity[index] = owners.HostAlias + "." + column + "=" + arcs.HostAlias + "." + column;
        }

        // WHY: LIMIT cleanup may choose a different native access plan. Select the observed FK
        // condition using full original identity, rather than guessing which 64 arcs disappeared.
        var source = owners.HostAlias + ".`From`";
        var exists = "EXISTS (SELECT 1 "
            + arcs.From
            + " WHERE "
            + arcs.Predicate
            + " AND "
            + string.Join(" AND ", identity)
            + ")";

        await using var command = host
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.CommandText = "SELECT "
            + source
            + " "
            + owners.From
            + " WHERE "
            + owners.Predicate
            + " AND "
            + source
            + " LIKE 'chain-%' AND "
            + (ownerOnly
                ? "NOT "
                : "")
            + exists
            + (excludeAnchor
                ? " AND " + source + " <> 'chain-001'"
                : "")
            + " ORDER BY "
            + source
            + " LIMIT 1";

        return await command.ExecuteScalarAsync(token) as string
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
        var text = "FROM "
            + sql.DelimitIdentifier(
                path[0]
                    .GetTableName()!)
            + " "
            + first;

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
                equality[component] = left
                    + "."
                    + sql.DelimitIdentifier(
                        foreign
                            .Properties[component]
                            .GetColumnName(childStore)!)
                    + "="
                    + right
                    + "."
                    + sql.DelimitIdentifier(
                        foreign
                            .PrincipalKey
                            .Properties[component]
                            .GetColumnName(parentStore)!);
            }

            text += " JOIN "
                + sql.DelimitIdentifier(
                    path[index]
                        .GetTableName()!)
                + " "
                + right
                + " ON "
                + string.Join(" AND ", equality);
        }

        return new OriginalJoin(
            text,
            first
            + ".`S0`=7 AND "
            + first
            + ".`Generation` <> (SELECT `ActiveGeneration` FROM `Maint_Scope` WHERE `S0`=7)",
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
