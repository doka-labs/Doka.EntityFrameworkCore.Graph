namespace Doka.Graph.Providers.Tests;

/// <summary>Consumes genuine temporary and installed node frontiers through public pair terminals.</summary>
public sealed class ProviderPairWorksetTests
{
    private readonly ProviderDatabaseFixture _fixture;

    public ProviderPairWorksetTests(
        ProviderDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Combines every selected native target with each explicit workspace storage mode.</summary>
    public static TheoryData<string, bool> Cases
    {
        get
        {
            var cases = new TheoryData<string, bool>();

            var targets = ProviderTarget.Selected();

            // WHY: Keep the selected IReadOnlyList indexed while expanding its targets into theory cases in selection
            // order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                var target = targets[index];

                cases.Add(target.Alias, false);
                cases.Add(target.Alias, true);
            }

            return cases;
        }
    }

    /// <summary>Proves native frontier use, duplicate/cycle handling, scope isolation and own Host writes.</summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public Task ExerciseAsync_NativeFrontiers_PreservePairAnswersAndTheExistingHostView(
        string target,
        bool installed
    ) => installed
        ? ExerciseAsync<PairInstalledContext>(
            target,
            PairMode.Answers,
            TestContext.Current.CancellationToken
        )
        : ExerciseAsync<PairTemporaryContext>(target, PairMode.Answers, TestContext.Current.CancellationToken);

    /// <summary>Separates exact rejection from an undecided bounded proof and releases actual workspace rows.</summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public Task ExerciseAsync_Transition_StopsReleaseTheNativeFrontierWithoutFabricatingANegativeAnswer(
        string target,
        bool installed
    ) => installed
        ? ExerciseAsync<PairInstalledContext>(
            target,
            PairMode.Budget,
            TestContext.Current.CancellationToken
        )
        : ExerciseAsync<PairTemporaryContext>(target, PairMode.Budget, TestContext.Current.CancellationToken);

    /// <summary>Preserves cancellation after a real Current read and leaves no native workspace residue.</summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public Task ExerciseAsync_CancellationAfterNativeCurrentExecution_ReleasesTheOwnedRoles(
        string target,
        bool installed
    ) => installed
        ? ExerciseAsync<PairInstalledContext>(
            target,
            PairMode.Cancellation,
            TestContext.Current.CancellationToken
        )
        : ExerciseAsync<PairTemporaryContext>(
            target,
            PairMode.Cancellation,
            TestContext.Current.CancellationToken
        );

    /// <summary>Required references and the zero-edge proof do not create unnecessary workspace tables.</summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public Task ExerciseAsync_SelfAndReferenceBoundaries_DoNotAllocateADatabaseFrontier(
        string target,
        bool installed
    ) => installed
        ? ExerciseAsync<PairInstalledContext>(
            target,
            PairMode.Early,
            TestContext.Current.CancellationToken
        )
        : ExerciseAsync<PairTemporaryContext>(target, PairMode.Early, TestContext.Current.CancellationToken);

    /// <summary>
    /// Retains converted component keys and principal-join endpoint identity in native pair worksets.
    /// </summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task CanReachAsync_ConvertedComponentsAndPrincipal_JoinsUseTheNativeFrontier(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        var probe = new PairProbe(database.Target, installed: false);
        await using var host = database.CreateContext<JoinedIdentityContext>(options =>
            new JoinedIdentityContext(
                new DbContextOptionsBuilder<JoinedIdentityContext>(options)
                    .AddInterceptors(probe)
                    .Options));

        await host.Database.EnsureCreatedAsync(cancellationToken);
        var first = new JoinedIdentityKey(
            JoinedIdentityKind.User,
            new JoinedIdentityId(Guid.Parse("018dbeef-1234-4567-8901-000000000001")));

        var second = new JoinedIdentityKey(
            JoinedIdentityKind.Group,
            new JoinedIdentityId(Guid.Parse("018dbeef-1234-4567-8901-000000000002")));

        var third = new JoinedIdentityKey(
            JoinedIdentityKind.Group,
            new JoinedIdentityId(Guid.Parse("018dbeef-1234-4567-8901-000000000003")));

        host.AddRange(
            JoinedIdentityNode.Create(1, first),
            JoinedIdentityNode.Create(2, second),
            JoinedIdentityNode.Create(3, third));

        host.AddRange(
            new JoinedIdentityEdge
            {
                Id = 11,
                FromStorageId = 1,
                ToStorageId = 2,
            },
            new JoinedIdentityEdge
            {
                Id = 12,
                FromStorageId = 2,
                ToStorageId = 3,
            },
            new JoinedIdentityEdge
            {
                Id = 13,
                FromStorageId = 1,
                ToStorageId = 2,
            },
            new JoinedIdentityEdge
            {
                Id = 14,
                FromStorageId = 3,
                ToStorageId = 1,
            });

        await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, cancellationToken);
        host.ChangeTracker.Clear();
        await using var transaction =
            await host.Database.BeginTransactionAsync(database.Target.ReadIsolation, cancellationToken);

        var graph = host
            .Graph<JoinedIdentityGraph>()
            .InGraph(1L);

        probe.Enabled = true;

        // Act
        var forward = await graph.CanReachAsync(first, third, cancellationToken);
        var cycled = await graph.CanReachAsync(third, second, cancellationToken);
        probe.Enabled = false;
        var remaining = await probe.CountRemainingAsync(
            host.Database.GetDbConnection(),
            transaction.GetDbTransaction(),
            cancellationToken);

        // Assert
        Assert.True(forward);
        Assert.True(cycled);
        Assert.True(probe.ObservedAllRoles);
        Assert.True(probe.ObservedSeed);
        Assert.True(probe.CurrentReads > 0);
        Assert.Equal(0L, remaining);
        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.Empty(host.ChangeTracker.Entries());
    }

    private async Task ExerciseAsync<TContext>(
        string target,
        PairMode mode,
        CancellationToken cancellationToken
    )
        where TContext : PairContext
    {
        // Arrange
        var localCancellationToken = cancellationToken;
        await using var database = await _fixture.CreateAsync(target, localCancellationToken, initializeSchema: false);
        var installed = typeof(TContext) == typeof(PairInstalledContext);
        var probe = new PairProbe(database.Target, installed);
        await using var host = database.CreateContext<TContext>(options =>
        {
            PairContext context = installed
                ? new PairInstalledContext(options, probe)
                : new PairTemporaryContext(options, probe);

            return (TContext)context;
        });

        await host.Database.EnsureCreatedAsync(localCancellationToken);
        host.AddRange(new PairInstance { Id = 1 }, new PairInstance { Id = 2 });

        foreach (var scope in new[] { 1L, 2L })
        {
            for (var index = 0; index < PairContext.Keys.Length; index++)
            {
                host.Add(
                    new PairNode
                    {
                        Graph = scope,
                        StorageId = index + 1,
                        Key = PairContext.Keys[index],
                    });
            }
        }

        host.AddRange(
            Edge(11, "alpha", "beta"),
            Edge(12, "alpha", "beta"),
            Edge(13, "alpha", "gamma"),
            Edge(14, "beta", "delta"),
            Edge(15, "gamma", "delta"),
            Edge(16, "delta", "alpha"),
            Edge(17, "beta", "beta"));

        await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, localCancellationToken);
        host.ChangeTracker.Clear();
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            localCancellationToken);

        var graph = host
            .Graph<PairGraph>()
            .InGraph(1L);

        var aliasExists = await host
            .Set<PairNode>()
            .AnyAsync(row => row.Graph == 1 && row.Key == "ALPHA", localCancellationToken);

        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(localCancellationToken);
        probe.CancelAfterCurrent = mode is PairMode.Cancellation
            ? cancellation
            : null;

        probe.Enabled = true;
        bool? first = null;
        bool? second = null;
        bool? third = null;
        bool? aliasAnswer = null;
        Exception? failure = null;
        Exception? aliasFailure = null;
        GraphReachabilityExploration? exploration = null;

        // Act
        switch (mode)
        {
            case PairMode.Answers:
                first = await graph.CanReachAsync("alpha", "omega", localCancellationToken);
                second = await graph.CanReachAsync("alpha", "delta", localCancellationToken);
                third = await host
                    .Graph<PairGraph>()
                    .InGraph(2L)
                    .CanReachAsync("alpha", "delta", localCancellationToken);

                aliasFailure = await Record.ExceptionAsync(async () =>
                {
                    aliasAnswer = await graph.CanReachAsync("ALPHA", "delta", localCancellationToken);
                });

                host.Add(Edge(18, "delta", "omega"));
                await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, localCancellationToken);
                host.ChangeTracker.Clear();
                exploration = await graph
                    .ReachabilityBetween("alpha", "omega")
                    .ExploreAsync(localCancellationToken);

                break;
            case PairMode.Budget:
                var bounded = graph.WithQueryOptions(new GraphQueryOptions { MaxExaminedTransitions = 1 });
                failure = await Record.ExceptionAsync(() =>
                    bounded.CanReachAsync("alpha", "omega", localCancellationToken));

                exploration = await bounded
                    .ReachabilityBetween("alpha", "omega")
                    .ExploreAsync(localCancellationToken);

                break;
            case PairMode.Cancellation:
                failure = await Record.ExceptionAsync(() => graph.CanReachAsync(
                    "alpha",
                    "omega",
                    cancellation.Token));

                break;
            case PairMode.Early:
                first = await graph.CanReachAsync("alpha", "alpha", localCancellationToken);
                failure = await Record.ExceptionAsync(() =>
                    graph.CanReachAsync("missing", "delta", localCancellationToken));

                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(mode));
        }

        probe.Enabled = false;
        var remaining = await probe.CountRemainingAsync(
            host.Database.GetDbConnection(),
            transaction.GetDbTransaction(),
            localCancellationToken);

        var recovered = await host
            .Set<PairNode>()
            .AsNoTracking()
            .LongCountAsync(cancellationToken: localCancellationToken);

        // Assert
        Assert.Equal(0L, remaining);
        Assert.Equal(10L, recovered);
        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Same(transaction, host.Database.CurrentTransaction);

        if (mode is PairMode.Early)
        {
            Assert.True(first);
            Assert.Equal(
                GraphReferenceRole.Node,
                Assert.IsType<GraphReferenceException>(failure)
                    .Role);

            Assert.Equal(0, probe.CurrentReads);
        }
        else
        {
            Assert.True(probe.CurrentReads > 0);
            Assert.True(probe.ObservedAllRoles);
            Assert.True(probe.ObservedSeed);
        }

        switch (mode)
        {
            case PairMode.Answers:
                Assert.False(first);
                Assert.True(second);
                Assert.False(third);
                Assert.True(exploration!.IsComplete);
                Assert.True(exploration.IsReachable);

                if (aliasExists)
                {
                    Assert.Null(aliasFailure);
                    Assert.True(aliasAnswer);
                }
                else
                {
                    Assert.Equal(
                        GraphReferenceRole.Node,
                        Assert.IsType<GraphReferenceException>(aliasFailure)
                            .Role);
                }

                break;
            case PairMode.Budget:
                Assert.Equal(
                    GraphBudgetKind.ExaminedTransitions,
                    Assert.IsType<GraphBudgetExceededException>(failure)
                        .Budget);

                Assert.Equal(GraphStopReason.TransitionLimit, exploration!.StopReason);
                Assert.Null(exploration.IsReachable);
                Assert.False(exploration.IsComplete);
                break;
            case PairMode.Cancellation:
                Assert.IsType<OperationCanceledException>(failure, exactMatch: false);
                Assert.True(cancellation.IsCancellationRequested);
                Assert.True(probe.CanceledAfterExecution);
                break;
            case PairMode.Early:
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(mode));
        }
    }

    private static PairEdge Edge(
        long id,
        string from,
        string to
    ) => new()
    {
        Graph = 1,
        Id = id,
        From = from,
        To = to,
    };

    private enum PairMode { Answers, Budget, Cancellation, Early }
}
