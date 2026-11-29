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

    /// <summary>Protects the old active graph while multiple committed batches capture actual writer changes.</summary>
    [Theory]
    [MemberData(nameof(Layouts))]
    public async Task SuccessAsync_CommittedOnline_RebuildPreservesLiveReadsAndGraphAndHostWriters(
        string target,
        string layout,
        bool named
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, layout, named, true, cancellationToken);

        // Act
        var result = named
            ? await SuccessAsync(database, NamedScope, true, cancellationToken)
            : await SuccessAsync(database, SimpleScope, false, cancellationToken);

        _output.WriteLine(
            "ONLINE_REBUILD_NATIVE "
            + JsonSerializer.Serialize(
                new
                {
                    Target = target,
                    Server = database.ServerFacts.Version,
                    Layout = layout,
                    Named = named,
                    Result = result,
                }));

        // Assert
        Assert.Equal(GraphRebuildMode.Online, result.Mode);
        Assert.Equal(GraphRebuildActivationState.ReplacementActive, result.Status.Activation);
        Assert.Equal(GraphRecoveryRequirement.NotRequired, result.Status.Recovery);
        Assert.Equal(GraphRebuildPhaseKind.PrepareCapture, result.Phases[0]);
        Assert.True(result.Phases.Count(phase => phase is GraphRebuildPhaseKind.Build) >= 2);
        var activation = Array.IndexOf(result.Phases, GraphRebuildPhaseKind.Activate);
        Assert.True(activation >= 0);
        Assert.NotEmpty(result.Phases.Skip(activation + 1));
        Assert.All(result.Phases.Skip(activation + 1), phase => Assert.Equal(GraphRebuildPhaseKind.Cleanup, phase));
        Assert.Equal(GraphRebuildPhaseKind.Cleanup, result.Phases[^1]);
        Assert.True(result.ReadAfterCapture);
        Assert.True(result.ReadAfterHostChange);
        Assert.Equal(GraphRemoveOutcome.Removed, result.Removal);
        Assert.Equal(2, result.HostSaved);
        Assert.True(result.Valid);
        Assert.False(result.OldPairReachable);
        Assert.True(result.NewPairReachable);
        Assert.Equal(1, result.NewPathHops);
        Assert.False(result.RemovedOriginalPresent);
        Assert.Equal("lonely", result.ChangedTarget);
        Assert.Equal(0L, result.TargetGenerationCount);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Preserves independent phase, activation and recovery outcomes for real native failures.</summary>
    [Theory]
    [MemberData(nameof(FailureCases))]
    public async Task FailureAsync_NativeFailureFamilies_KeepCommitActivationAndRecoverySeparate(
        string target,
        bool named,
        string scenario
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, "both", named, false, cancellationToken);

        // Act
        var result = named
            ? await FailureAsync(database, NamedScope, scenario, cancellationToken)
            : await FailureAsync(database, SimpleScope, scenario, cancellationToken);

        _output.WriteLine(
            "ONLINE_REBUILD_NATIVE_FAILURE "
            + JsonSerializer.Serialize(
                new
                {
                    Target = target,
                    Server = database.ServerFacts.Version,
                    Named = named,
                    Scenario = scenario,
                    result.Phases,
                    result.Boundary,
                    BeforeRecovery = result.Before,
                    AfterRecovery = result.After,
                }));

        // Assert
        Assert.NotNull(result.Failure);
        Assert.NotNull(result.Boundary);
        Assert.Equal(GraphRecoveryRequirement.NotRequired, result.After.Recovery);
        Assert.Equal(0, database.Probe.OpenReaders);

        switch (scenario)
        {
            case "no-commit":
            case "not-executed":
                Assert.IsType<InvalidOperationException>(result.Failure);
                Assert.Equal([GraphRebuildPhaseKind.PrepareCapture], result.Phases);
                Assert.Equal(GraphRebuildActivationState.NoReplacementActive, result.After.Activation);
                break;
            case "wrong-bind":
            case "swallowed-failure":
                Assert.Same(result.Caught, result.Failure);
                Assert.Equal([GraphRebuildPhaseKind.PrepareCapture], result.Phases);
                Assert.Equal(GraphRebuildPhaseKind.PrepareCapture, result.Boundary.FailedPhase);
                break;
            case "cancel":
                Assert.IsType<OperationCanceledException>(result.Failure, exactMatch: false);
                Assert.Contains(GraphRebuildPhaseKind.Abort, result.Phases);
                Assert.False(result.AbortWasCanceled);
                Assert.Equal(GraphRebuildActivationState.NoReplacementActive, result.After.Activation);
                break;
            case "cleanup-failure":
                Assert.Same(result.Expected, result.Failure);
                Assert.Equal(GraphRebuildActivationState.ReplacementActive, result.Boundary.Activation);
                Assert.Equal(GraphRecoveryRequirement.Required, result.Boundary.Recovery);
                Assert.Equal(GraphRebuildPhaseKind.Cleanup, result.Before.RequiredPhase);
                Assert.Equal(GraphRebuildActivationState.ReplacementActive, result.After.Activation);
                break;
            case "unknown-observation":
                Assert.Same(result.Expected, result.Failure);
                Assert.True(result.ObservationFaults > 0);
                Assert.Equal(GraphRebuildActivationState.Unknown, result.Boundary.Activation);
                Assert.Equal(GraphRecoveryRequirement.Unknown, result.Boundary.Recovery);
                Assert.DoesNotContain(GraphRebuildPhaseKind.Cleanup, result.Phases);
                Assert.DoesNotContain(GraphRebuildPhaseKind.Abort, result.Phases);
                Assert.Equal(GraphRebuildPhaseKind.Cleanup, result.Before.RequiredPhase);
                Assert.Equal(GraphRebuildActivationState.ReplacementActive, result.After.Activation);
                break;
            case "lost-invocation":
                Assert.Same(result.Expected, result.Failure);
                Assert.Equal(GraphRebuildActivationState.NoReplacementActive, result.Before.Activation);
                Assert.Equal(GraphRebuildPhaseKind.Abort, result.Before.RequiredPhase);
                Assert.Equal(GraphRecoveryRequirement.Required, result.Before.Recovery);
                Assert.Equal(GraphRebuildActivationState.NoReplacementActive, result.After.Activation);
                break;
            default:
                throw new InvalidOperationException("Unknown native online acceptance scenario.");
        }
    }

    /// <summary>Explicit online invocation never falls back to an ordinary write-paused rebuild.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task RebuildOnlineAsync_UnconfiguredOnlineStorage_RejectsWithoutInvokingAHostPhase(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database =
            await MaintenanceFixture.CreateAsync(_servers, target, "native", false, cancellationToken);

        await using var caller = database.CreateContext();
        var invoked = false;

        // Act
        var failure = await Record.ExceptionAsync(() => SimpleScope(caller, 7L)
            .Maintenance()
            .RebuildOnlineAsync(
                (_, _) =>
                {
                    invoked = true;
                    return Task.CompletedTask;
                },
                cancellationToken));

        // Assert
        Assert.IsType<GraphQueryException>(failure);
        Assert.False(invoked);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    private async Task<NativeDatabase> CreateAsync(
        string target,
        string layout,
        bool named,
        bool large,
        CancellationToken cancellationToken
    )
    {
        var database =
            await MaintenanceFixture.CreateAsync(_servers, target, layout, named, cancellationToken, online: true);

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

    private static async Task<SuccessResult> SuccessAsync<TEdgeKey>(
        NativeDatabase database,
        Func<NativeContext, long, GraphScope<long, string, TEdgeKey>> scope,
        bool named,
        CancellationToken cancellationToken
    )
        where TEdgeKey : notnull
    {
        await using var caller = database.CreateContext();
        var phases = new List<GraphRebuildPhaseKind>();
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
                        readAfterCapture =
                            await ReadPairAsync(database, scope, "first", "second", callbackCancellationToken);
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
                            .SingleAsync(
                                row =>
                                    row.StorageId == s_changedOriginal,
                                callbackCancellationToken);

                        original.To = "lonely";
                        writer.Add(
                            new MaintenanceFixture.Original
                            {
                                StorageId = s_addedOriginal,
                                GraphId = 7,
                                From = "first",
                                To = "isolate",
                                Kind = "D",
                                Enabled = true,
                            });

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
        await using var inspection =
            await caller.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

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
        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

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
