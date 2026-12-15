namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Qualifies actual native online phases, live writers and independent committed-state recovery.</summary>
public sealed partial class GraphOnlineRebuildTests
{
    private static readonly Guid s_removedOriginal = new("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
    private static readonly Guid s_changedOriginal = new("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");
    private static readonly Guid s_addedOriginal = new("eeeeeeee-eeee-eeee-eeee-eeeeeeeeeeee");
    private readonly ITestOutputHelper _output;
    private readonly GraphDatabaseFixture _servers;

    public GraphOnlineRebuildTests(
        GraphDatabaseFixture servers,
        ITestOutputHelper output
    )
    {
        _servers = servers;
        _output = output;
    }

    /// <summary>Exercises simple and named originals with all native/compact adjacency choices.</summary>
    public static TheoryData<string, string, bool> Layouts => MaintenanceFixture.Layouts();

    /// <summary>Uses representative actual compact storage for independent failure families.</summary>
    public static TheoryData<string, bool, string> FailureCases
    {
        get
        {
            var cases = new TheoryData<string, bool, string>();
            var targets = MariaDbTarget.Selected();

            // WHY: Preserve the selected native target list order when generating the fixture cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var target = 0; target < targets.Count; target++)
            {
                foreach (var named in new[] { false, true })
                {
                    foreach (var scenario in new[]
                        {
                            "no-commit",
                            "wrong-bind",
                            "swallowed-failure",
                            "cancel",
                            "cleanup-failure",
                            "unknown-observation",
                            "lost-invocation",
                            "not-executed",
                        })
                    {
                        cases.Add(targets[target].Alias, named, scenario);
                    }
                }
            }

            return cases;
        }
    }

    private async Task<NativeDatabase> CreateAsync(
        string target,
        string layout,
        bool named,
        bool large,
        CancellationToken cancellationToken
    )
    {
        var database = await MaintenanceFixture.CreateAsync(
            _servers,
            target,
            layout,
            named,
            cancellationToken,
            online: true);

        try
        {
            await using var setup = database.CreateContext();
            await setup.Database.OpenConnectionAsync(cancellationToken);

            if (large)
            {
                await SeedChainAsync(setup, cancellationToken);
            }

            await using var transaction = await setup.Database.BeginTransactionAsync(
                IsolationLevel.RepeatableRead,
                cancellationToken);

            if (named)
            {
                await NamedScope(setup, 7L)
                    .RebuildAsync(cancellationToken);
            }
            else
            {
                await SimpleScope(setup, 7L)
                    .RebuildAsync(cancellationToken);
            }

            await transaction.CommitAsync(cancellationToken);

            return database;
        }
        catch (Exception primary)
        {
            try
            {
                await database.DisposeAsync();
            }
            catch (Exception cleanup)
            {
                throw new AggregateException(primary, cleanup);
            }

            throw;
        }
    }

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    private static async Task<SuccessResult> SuccessAsync<TEdgeKey>(
        NativeDatabase database,
        Func<NativeContext, long, GraphScope<long, string, TEdgeKey>> scope,
        bool named,
        CancellationToken cancellationToken
    )
        where TEdgeKey : notnull
    {
        await using var caller = database.CreateContext();
        List<GraphRebuildPhaseKind> phases = [];
        var changedHost = false;
        var removal = GraphRemoveOutcome.AlreadyAbsent;
        var readAfterCapture = false;
        var readAfterHostChange = false;
        var hostSaved = 0;
        var receipt = await scope(caller, 7L)
            .Maintenance()
            .RebuildOnlineAsync(
                async (phase, callbackCancellationToken) =>
                {
                    phases.Add(phase.Kind);
                    await ExecuteAsync(database, scope, phase, callbackCancellationToken);

                    if (phase.Kind is GraphRebuildPhaseKind.PrepareCapture)
                    {
                        await using var writer = database.CreateContext();
                        await using var transaction = await writer.Database.BeginTransactionAsync(
                            IsolationLevel.RepeatableRead,
                            callbackCancellationToken);

                        removal = named
                            ? (await NamedScope(writer, 7L)
                                .Mutations()
                                .Edge(s_removedOriginal)
                                .RemoveAsync(callbackCancellationToken)).Outcome
                            : (await SimpleScope(writer, 7L)
                                .Mutations()
                                .Edge("first", "second", EdgeKind.Directed)
                                .RemoveAsync(callbackCancellationToken)).Outcome;

                        await transaction.CommitAsync(callbackCancellationToken);
                        readAfterCapture = await ReadPairAsync(
                            database,
                            scope,
                            "first",
                            "second",
                            callbackCancellationToken);
                    }

                    if (phase.Kind is GraphRebuildPhaseKind.Build
                        && !changedHost)
                    {
                        changedHost = true;
                        await using var writer = database.CreateContext();
                        await using var transaction = await writer.Database.BeginTransactionAsync(
                            IsolationLevel.RepeatableRead,
                            callbackCancellationToken);

                        var original = await writer
                            .Set<MaintenanceFixture.Original>()
                            .SingleAsync(row => row.StorageId == s_changedOriginal, callbackCancellationToken);

                        original.To = "lonely";
                        writer.Add(AddedIsolateOriginal());

                        hostSaved = await writer.SaveGraphHostChangesAsync(
                            writer.SaveChangesAsync,
                            callbackCancellationToken);

                        await transaction.CommitAsync(callbackCancellationToken);
                        readAfterHostChange = await ReadPairAsync(
                            database,
                            scope,
                            "first",
                            "isolate",
                            callbackCancellationToken);
                    }
                },
                cancellationToken);

        var status = await scope(caller, 7L)
            .Maintenance()
            .InspectOnlineRebuildAsync(cancellationToken);

        await caller.Database.OpenConnectionAsync(cancellationToken);
        await using var inspection = await caller.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var graph = scope(caller, 7L);
        var valid = await graph
            .Maintenance()
            .ValidateAsync(cancellationToken);

        var oldPair = await graph.CanReachAsync("first", "second", cancellationToken);
        var newPair = await graph.CanReachAsync("first", "isolate", cancellationToken);
        var path = await graph
            .PathsBetween("first", "isolate")
            .ShortestAsync(cancellationToken);

        var removed = await caller
            .Set<MaintenanceFixture.Original>()
            .AsNoTracking()
            .AnyAsync(row => row.StorageId == s_removedOriginal, cancellationToken);

        var changed = await caller
            .Set<MaintenanceFixture.Original>()
            .AsNoTracking()
            .Where(row => row.StorageId == s_changedOriginal)
            .Select(row => row.To)
            .SingleAsync(cancellationToken);

        var targets = await MaintenanceFixture.ScalarAsync(
            caller,
            "SELECT COUNT(*) FROM `Maint_Scope` WHERE `TargetGeneration` IS NOT NULL",
            cancellationToken);

        return new SuccessResult(
            receipt.Mode,

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            phases.ToArray(),
            status,
            readAfterCapture,
            readAfterHostChange,
            removal,
            hostSaved,
            valid.IsValid,
            oldPair,
            newPair,
            path.Path?.Count,
            removed,
            changed,
            targets);
    }

    private static MaintenanceFixture.Original AddedIsolateOriginal() => new()
    {
        StorageId = s_addedOriginal,
        GraphId = 7,
        From = "first",
        To = "isolate",
        Kind = "D",
        Enabled = true,
    };

    private static async Task ExecuteAsync<TEdgeKey>(
        NativeDatabase database,
        Func<NativeContext, long, GraphScope<long, string, TEdgeKey>> scope,
        GraphRebuildPhase<long, string, TEdgeKey> phase,
        CancellationToken cancellationToken
    )
        where TEdgeKey : notnull
    {
        await using var host = database.CreateContext();
        await using var transaction =
            await host.Database.BeginTransactionAsync(phase.RequiredIsolation, cancellationToken);

        await phase.ExecuteAsync(scope(host, phase.Graph.Key), cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    private static async Task<bool> ReadPairAsync<TEdgeKey>(
        NativeDatabase database,
        Func<NativeContext, long, GraphScope<long, string, TEdgeKey>> scope,
        string from,
        string to,
        CancellationToken cancellationToken
    )
        where TEdgeKey : notnull
    {
        await using var host = database.CreateContext();
        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        return await scope(host, 7L)
            .CanReachAsync(from, to, cancellationToken);
    }

    private static async Task SeedChainAsync(
        NativeContext context,
        CancellationToken cancellationToken
    )
    {
        for (var index = 1; index <= 80; index++)
        {
            var physical = (1000 + index).ToString("x32", CultureInfo.InvariantCulture);
            var name = "chain-" + index.ToString("D3", CultureInfo.InvariantCulture);
            await context.Database.ExecuteSqlInterpolatedAsync(
                $"""
                INSERT INTO `MaintNodes` (`StorageId`,`GraphId`,`Id`,`Enabled`,`Payload`)
                VALUES (UNHEX({physical}),7,{name},1,'ok')
                """,
                cancellationToken);

            if (index < 80)
            {
                var original = (2000 + index).ToString("x32", CultureInfo.InvariantCulture);
                var next = "chain-" + (index + 1).ToString("D3", CultureInfo.InvariantCulture);
                await context.Database.ExecuteSqlInterpolatedAsync(
                    $"""
                    INSERT INTO `MaintOriginals` (`StorageId`,`GraphId`,`From`,`To`,`Kind`,`Enabled`)
                    VALUES (UNHEX({original}),7,{name},{next},'D',1)
                    """,
                    cancellationToken);
            }
        }
    }

    private static GraphScope<long, string, Guid> NamedScope(
        NativeContext context,
        long graph
    ) => context
        .Graph<MaintenanceFixture.NamedGraph>()
        .InGraph(graph);

    private static GraphScope<long, string, SimpleEdgeKey<string>> SimpleScope(
        NativeContext context,
        long graph
    ) => context
        .Graph<MaintenanceFixture.SimpleGraph>()
        .InGraph(graph);

    private sealed record SuccessResult(
        GraphRebuildMode Mode,
        GraphRebuildPhaseKind[] Phases,
        GraphOnlineRebuildStatus Status,
        bool ReadAfterCapture,
        bool ReadAfterHostChange,
        GraphRemoveOutcome Removal,
        int HostSaved,
        bool Valid,
        bool OldPairReachable,
        bool NewPairReachable,
        int? NewPathHops,
        bool RemovedOriginalPresent,
        string ChangedTarget,
        long TargetGenerationCount
    );
}
