namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Checks that study state follows authoritative facts through actual committed online phases.</summary>
public sealed class DynamicReachabilityOnlineStudyTests
{
    private readonly GraphDatabaseFixture _fixture;

    public DynamicReachabilityOnlineStudyTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Gets existing native target and experimental strategy combinations.</summary>
    public static TheoryData<string, int> Cases => DynamicReachabilityNativeStudyTests.Cases;

    /// <summary>Gets capture loss and activation acknowledgement loss on the existing target/strategy matrix.</summary>
    public static TheoryData<string, int, string> ProcessCases
    {
        get
        {
            var cases = new TheoryData<string, int, string>();
            var targets = MariaDbTarget.Selected();

            // WHY: Preserve the selected native target list order when generating the fixture cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                for (var strategy = 0; strategy < 5; strategy++)
                {
                    cases.Add(targets[index].Alias, strategy, "PrepareCapture");
                    cases.Add(targets[index].Alias, strategy, "Activate");
                }
            }

            return cases;
        }
    }

    /// <summary>Intervening writes affect both the study and the published native reader without a guard gap.</summary>
    [Theory(Explicit = true)]
    [Trait("Lane", "Study")]
    [MemberData(nameof(Cases))]
    public async Task RebuildOnlineAsync_OnlinePhaseCommits_RevalidateStudyInputAndNativeReader(
        string target,
        int strategy
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var caller = database.CreateContext();
        await using var observation = database.CreateContext();
        var study = new NativeDynamicReachabilityStudy(observation, (StudyReachabilityStrategy)strategy);
        List<(long[] Candidate, long[] Native)> comparisons = [];
        List<GraphRebuildPhaseKind> phases = [];

        // Act
        var receipt = await caller
            .Graph<NativeDirectedGraph>()
            .InGraph(7L)
            .Maintenance()
            .RebuildOnlineAsync(
                async (phase, callbackCancellationToken) =>
                {
                    phases.Add(phase.Kind);
                    await using (var host = database.CreateContext())
                    await using (var transaction = await host.Database.BeginTransactionAsync(
                        phase.RequiredIsolation,
                        callbackCancellationToken))
                    {
                        await phase.ExecuteAsync(
                            host
                                .Graph<NativeDirectedGraph>()
                                .InGraph(7L),
                            callbackCancellationToken);

                        await transaction.CommitAsync(callbackCancellationToken);
                    }

                    if (phase.Kind is GraphRebuildPhaseKind.PrepareCapture)
                    {
                        await using var writer = database.CreateContext();
                        await using var change = await writer.Database.BeginTransactionAsync(
                            IsolationLevel.RepeatableRead,
                            callbackCancellationToken);

                        var graph = writer
                            .Graph<NativeDirectedGraph>()
                            .InGraph(7L);

                        await graph
                            .Mutations()
                            .Edge(40, 41)
                            .RemoveAsync(callbackCancellationToken);

                        await graph
                            .Mutations()
                            .AddEdgeAsync(1, 80, callbackCancellationToken);

                        var original = await writer
                            .Set<NativeEdge>()
                            .SingleAsync(
                                edge => edge.GraphId == 7
                                    && edge.FromId == 20
                                    && edge.ToId == 21,
                                callbackCancellationToken);

                        original.ToId = 75;
                        await writer.SaveGraphHostChangesAsync(
                            writer.SaveChangesAsync,
                            callbackCancellationToken);

                        await change.CommitAsync(callbackCancellationToken);
                    }

                    await using var read = await observation.Database.BeginTransactionAsync(
                        IsolationLevel.RepeatableRead,
                        callbackCancellationToken);

                    var candidate = await study.ReachedAsync(1, false, callbackCancellationToken);
                    var native = await observation
                        .Graph<NativeDirectedGraph>()
                        .InGraph(7L)
                        .Structural()
                        .ReachableFrom(1)
                        .IncludingAnchor()
                        .Select(node => node.Key)
                        .OrderBy(key => key)
                        .ToListAsync(callbackCancellationToken);

                    // WHY: Keep this eager materialization explicit instead of using a spread.
                    // ReSharper disable once UseCollectionExpression
                    comparisons.Add((candidate, native.ToArray()));
                },
                cancellationToken);

        var status = await caller
            .Graph<NativeDirectedGraph>()
            .InGraph(7L)
            .Maintenance()
            .InspectOnlineRebuildAsync(cancellationToken);

        // Assert
        Assert.Equal(GraphRebuildMode.Online, receipt.Mode);
        Assert.Contains(GraphRebuildPhaseKind.Build, phases);
        Assert.Contains(GraphRebuildPhaseKind.Activate, phases);
        Assert.Equal(GraphRebuildPhaseKind.Cleanup, phases[^1]);
        Assert.All(comparisons, pair => Assert.Equal(pair.Candidate, pair.Native));
        Assert.Equal(GraphRebuildActivationState.ReplacementActive, status.Activation);
        Assert.Equal(GraphRecoveryRequirement.NotRequired, status.Recovery);
    }

    /// <summary>Resolves committed-phase process loss through fresh public inspection and recovery.</summary>
    [Theory(Explicit = true)]
    [Trait("Lane", "Study")]
    [MemberData(nameof(ProcessCases))]
    public async Task Start_ProcessLossAfterPhaseCommit_PreservesDurableRecovery(
        string target,
        int strategy,
        string lostPhase
    )
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var childConnection = Environment.GetEnvironmentVariable("DOKA_GRAPH_STUDY_ONLINE_CONNECTION");

        if (childConnection is not null)
        {
            // WHY: The child executes this exact test assembly/model, so no second approximate mapping
            // can accidentally claim compatible durable ownership. The parent owns the only fixture DB.
            var selected = MariaDbTarget
                .Selected()
                .Single(value => value.Alias == target);

            var options = new DbContextOptionsBuilder<NativeContext>()
                .UseMySql(childConnection, selected.NativeVersion, provider => provider.UseGraphs())
                .ReplaceService<IModelCacheKeyFactory, NativeModelCacheKeyFactory>()
                .Options;

            NativeContext ChildContext() => new(options)
            {
                Configuration = ConfigureOnline,
                EngineVersion = selected.ServerVersion,
            };

            await using var caller = ChildContext();
            await caller
                .Graph<NativeDirectedGraph>()
                .InGraph(7L)
                .Maintenance()
                .RebuildOnlineAsync(
                    async (phase, callbackCancellationToken) =>
                    {
                        await using var host = ChildContext();
                        await using var transaction = await host.Database.BeginTransactionAsync(
                            phase.RequiredIsolation,
                            callbackCancellationToken);

                        await phase.ExecuteAsync(
                            host
                                .Graph<NativeDirectedGraph>()
                                .InGraph(7L),
                            callbackCancellationToken);

                        await transaction.CommitAsync(callbackCancellationToken);

                        if (phase.Kind.ToString() == lostPhase)
                        {
                            // WHY: Exit before the runner can observe callback return or run compensation.
                            // The parent's process outcome provides no acknowledgement of which phase committed.
                            Environment.Exit(17);
                        }
                    },
                    cancellationToken);

            throw new InvalidOperationException("The requested committed phase was not reached by the child.");
        }

        // Arrange
        await using var database = await CreateAsync(target, cancellationToken);
        await using var parent = database.CreateContext();
        var start = new ProcessStartInfo("dotnet")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };

        start.ArgumentList.Add(typeof(DynamicReachabilityOnlineStudyTests).Assembly.Location);
        start.ArgumentList.Add("-noLogo");
        start.ArgumentList.Add("-noColor");

        // WHY: A method filter alone does not enable this explicit study case in the child runner.
        start.ArgumentList.Add("-explicit");
        start.ArgumentList.Add("on");
        start.ArgumentList.Add("-trait");
        start.ArgumentList.Add("Lane=Study");
        start.ArgumentList.Add("-method");
        start.ArgumentList.Add(
            typeof(DynamicReachabilityOnlineStudyTests).FullName
            + ".Start_ProcessLossAfterPhaseCommit_PreservesDurableRecovery");

        start.ArgumentList.Add("-displayName");
        start.ArgumentList.Add($"*strategy: {strategy}, lostPhase: \"{lostPhase}\")");
        start.ArgumentList.Add("-preEnumerateTheories");
        start.Environment["DOKA_GRAPH_TEST_TARGET"] = target;
        start.Environment["DOKA_GRAPH_STUDY_ONLINE_CONNECTION"] = parent.Database.GetConnectionString()!;

        // WHY: Arrange declares the results that Act assigns, partly inside try blocks or closures, and Assert reads.
        // ReSharper disable once JoinDeclarationAndInitializer
        GraphOnlineRebuildStatus before;

        // WHY: Arrange declares after so the sections stay separate; Act assigns it and Assert reads it.
        // ReSharper disable once JoinDeclarationAndInitializer
        GraphOnlineRebuildStatus after;
        long[] reached;

        using var deadline = TestExecutionPolicy.CreateWatchdog(cancellationToken);

        // Act
        using var child = Process.Start(start) ?? throw new InvalidOperationException("Study child did not start.");
        var standard = child.StandardOutput.ReadToEndAsync(deadline.Token);
        var errors = child.StandardError.ReadToEndAsync(deadline.Token);

        try
        {
            await child.WaitForExitAsync(deadline.Token);
            await Task.WhenAll(standard, errors);
        }
        finally
        {
            if (!child.HasExited)
            {
                child.Kill(true);
                await child.WaitForExitAsync(CancellationToken.None);
            }
        }

        // A fresh process/context observes persistent facts; neither the child's exit nor a stale
        // process-local index is used to infer activation or delete the previous generation.
        await using var reopened = database.CreateContext();
        before = await reopened
            .Graph<NativeDirectedGraph>()
            .InGraph(7L)
            .Maintenance()
            .InspectOnlineRebuildAsync(cancellationToken);

        after = await reopened
            .Graph<NativeDirectedGraph>()
            .InGraph(7L)
            .Maintenance()
            .RecoverOnlineRebuildAsync(
                async (phase, callbackCancellationToken) =>
                {
                    await using var host = database.CreateContext();
                    await using var transaction = await host.Database.BeginTransactionAsync(
                        phase.RequiredIsolation,
                        callbackCancellationToken);

                    await phase.ExecuteAsync(
                        host
                            .Graph<NativeDirectedGraph>()
                            .InGraph(7L),
                        callbackCancellationToken);

                    await transaction.CommitAsync(callbackCancellationToken);
                },
                cancellationToken);

        await using (
            await reopened.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken))
        {
            var study = new NativeDynamicReachabilityStudy(reopened, (StudyReachabilityStrategy)strategy);
            reached = await study.ReachedAsync(1, false, cancellationToken);
            await reopened
                .Graph<NativeDirectedGraph>()
                .InGraph(7L)
                .Mutations()
                .AddEdgeAsync(1, 80, cancellationToken);
        }

        // Assert
        Assert.Equal(17, child.ExitCode);
        Assert.Equal(GraphRecoveryRequirement.Required, before.Recovery);
        Assert.Equal(
            lostPhase is "Activate"
                ? GraphRebuildPhaseKind.Cleanup
                : GraphRebuildPhaseKind.Abort,
            before.RequiredPhase);

        Assert.Equal(GraphRecoveryRequirement.NotRequired, after.Recovery);
        Assert.Equal(
            Enumerable
                .Range(1, 80)
                .Select(value => (long)value),
            reached);
    }

    private async Task<NativeDatabase> CreateAsync(
        string target,
        CancellationToken cancellationToken
    )
    {
        var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigureOnline,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        // WHY: The setup context is disposed before the test continues with its own contexts.
        // ReSharper disable once ConvertToUsingDeclaration
        await using (var setup = database.CreateContext())
        {
            await setup.Database.ExecuteSqlRawAsync("INSERT INTO NativeGraphs (Id) VALUES (7)", cancellationToken);

            for (var node = 1; node <= 80; node++)
            {
                await setup.Database.ExecuteSqlInterpolatedAsync(
                    $"INSERT INTO NativeNodes (GraphId, Id, TenantId, Enabled) VALUES (7,{node},0,1)",
                    cancellationToken);
            }

            // WHY: Both endpoint rows must exist before an original edge is inserted; the actual
            // migration-managed FK remains enabled throughout setup and online qualification.
            for (var node = 1; node < 80; node++)
            {
                var next = node + 1;

                await setup.Database.ExecuteSqlInterpolatedAsync(
                    $"INSERT INTO NativeEdges (GraphId,FromId,ToId,TenantId,Enabled) VALUES (7,{node},{next},0,1)",
                    cancellationToken);
            }

            await using var transaction = await setup.Database.BeginTransactionAsync(
                IsolationLevel.RepeatableRead,
                cancellationToken);

            await setup
                .Graph<NativeDirectedGraph>()
                .InGraph(7L)
                .Maintenance()
                .RebuildAsync(cancellationToken);

            await transaction.CommitAsync(cancellationToken);
        }

        return database;
    }

    private static void ConfigureOnline(
        ModelBuilder model
    )
    {
        NativeStudyModel.ConfigureScalar(model);
        model.HasGraph<NativeDirectedGraph>(graph => graph.Adjacency(storage =>
            storage
                .ToTables("StudyOnline")
                .EnableOnlineRebuild()));
    }
}
