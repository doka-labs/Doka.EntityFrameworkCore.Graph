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
    public async Task CanReachAsync_NativeFrontiers_PreservePairAnswersAndTheExistingHostView(
        string target,
        bool installed
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var resources = new GraphTestResources();
        var workset = installed
            ? await ArrangeAsync<PairInstalledContext>(resources, target, false, cancellationToken)
            : await ArrangeAsync<PairTemporaryContext>(resources, target, false, cancellationToken);

        // Act
        var first = await workset.Graph.CanReachAsync("alpha", "omega", cancellationToken);
        var second = await workset.Graph.CanReachAsync("alpha", "delta", cancellationToken);
        var third = await workset
            .Host
            .Graph<PairGraph>()
            .InGraph(2L)
            .CanReachAsync("alpha", "delta", cancellationToken);

        workset.Host.Add(Edge(18, "delta", "omega"));
        await workset.Host.SaveGraphHostChangesAsync(workset.Host.SaveChangesAsync, cancellationToken);
        workset.Host.ChangeTracker.Clear();
        var exploration = await workset
            .Graph
            .ReachabilityBetween("alpha", "omega")
            .ExploreAsync(cancellationToken);

        workset.Probe.Enabled = false;
        var remaining = await workset.RemainingAsync(cancellationToken);
        var recovered = await workset.RecoveredAsync(cancellationToken);

        // Assert
        Assert.False(first);
        Assert.True(second);
        Assert.False(third);
        Assert.True(exploration.IsComplete);
        Assert.True(exploration.IsReachable);
        AssertNativeFrontier(workset.Probe);
        AssertReleased(workset, remaining, recovered);
    }

    /// <summary>Resolves a case-variant endpoint exactly as the native key collation compares it.</summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task CanReachAsync_CaseVariantEndpoint_FollowsTheNativeKeyCollation(
        string target,
        bool installed
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var resources = new GraphTestResources();
        var workset = installed
            ? await ArrangeAsync<PairInstalledContext>(resources, target, false, cancellationToken)
            : await ArrangeAsync<PairTemporaryContext>(resources, target, false, cancellationToken);

        // Act
        var aliasAnswer = false;
        var aliasFailure = await Record.ExceptionAsync(async () =>
        {
            aliasAnswer = await workset.Graph.CanReachAsync("ALPHA", "delta", cancellationToken);
        });

        workset.Probe.Enabled = false;
        var remaining = await workset.RemainingAsync(cancellationToken);
        var recovered = await workset.RecoveredAsync(cancellationToken);

        // Assert
        // WHY: The native comparison is the oracle: a key collation that matches the case variant must let Graph
        // answer through the native frontier, and one that distinguishes it must reject the endpoint as an unknown
        // node before any frontier read.
        if (workset.AliasExists)
        {
            Assert.Null(aliasFailure);
            Assert.True(aliasAnswer);
            AssertNativeFrontier(workset.Probe);
        }
        else
        {
            Assert.Equal(
                GraphReferenceRole.Node,
                Assert.IsType<GraphReferenceException>(aliasFailure)
                    .Role);

            Assert.Equal(0, workset.Probe.CurrentReads);
        }

        AssertReleased(workset, remaining, recovered);
    }

    /// <summary>Separates exact rejection from an undecided bounded proof and releases actual workspace rows.</summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task CanReachAsync_Transition_StopsReleaseTheNativeFrontierWithoutFabricatingANegativeAnswer(
        string target,
        bool installed
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var resources = new GraphTestResources();
        var workset = installed
            ? await ArrangeAsync<PairInstalledContext>(resources, target, false, cancellationToken)
            : await ArrangeAsync<PairTemporaryContext>(resources, target, false, cancellationToken);

        // Act
        var bounded = workset.Graph.WithQueryOptions(new GraphQueryOptions { MaxExaminedTransitions = 1 });
        var failure = await Record.ExceptionAsync(() =>
            bounded.CanReachAsync("alpha", "omega", cancellationToken));

        var exploration = await bounded
            .ReachabilityBetween("alpha", "omega")
            .ExploreAsync(cancellationToken);

        workset.Probe.Enabled = false;
        var remaining = await workset.RemainingAsync(cancellationToken);
        var recovered = await workset.RecoveredAsync(cancellationToken);

        // Assert
        Assert.Equal(
            GraphBudgetKind.ExaminedTransitions,
            Assert.IsType<GraphBudgetExceededException>(failure)
                .Budget);

        Assert.Equal(GraphStopReason.TransitionLimit, exploration.StopReason);
        Assert.Null(exploration.IsReachable);
        Assert.False(exploration.IsComplete);
        AssertNativeFrontier(workset.Probe);
        AssertReleased(workset, remaining, recovered);
    }

    /// <summary>Preserves cancellation after a real Current read and leaves no native workspace residue.</summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task CanReachAsync_CancellationAfterNativeCurrentExecution_ReleasesTheOwnedRoles(
        string target,
        bool installed
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var resources = new GraphTestResources();
        var workset = installed
            ? await ArrangeAsync<PairInstalledContext>(resources, target, true, cancellationToken)
            : await ArrangeAsync<PairTemporaryContext>(resources, target, true, cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(() => workset.Graph.CanReachAsync(
            "alpha",
            "omega",
            workset.Cancellation.Token));

        workset.Probe.Enabled = false;
        var remaining = await workset.RemainingAsync(cancellationToken);
        var recovered = await workset.RecoveredAsync(cancellationToken);

        // Assert
        Assert.IsType<OperationCanceledException>(failure, exactMatch: false);
        Assert.True(workset.Cancellation.IsCancellationRequested);
        Assert.True(workset.Probe.CanceledAfterExecution);
        AssertNativeFrontier(workset.Probe);
        AssertReleased(workset, remaining, recovered);
    }

    /// <summary>Required references and the zero-edge proof do not create unnecessary workspace tables.</summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task CanReachAsync_SelfAndReferenceBoundaries_DoNotAllocateADatabaseFrontier(
        string target,
        bool installed
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var resources = new GraphTestResources();
        var workset = installed
            ? await ArrangeAsync<PairInstalledContext>(resources, target, false, cancellationToken)
            : await ArrangeAsync<PairTemporaryContext>(resources, target, false, cancellationToken);

        // Act
        var self = await workset.Graph.CanReachAsync("alpha", "alpha", cancellationToken);
        var failure = await Record.ExceptionAsync(() =>
            workset.Graph.CanReachAsync("missing", "delta", cancellationToken));

        workset.Probe.Enabled = false;
        var remaining = await workset.RemainingAsync(cancellationToken);
        var recovered = await workset.RecoveredAsync(cancellationToken);

        // Assert
        Assert.True(self);
        Assert.Equal(
            GraphReferenceRole.Node,
            Assert.IsType<GraphReferenceException>(failure)
                .Role);

        Assert.Equal(0, workset.Probe.CurrentReads);
        AssertReleased(workset, remaining, recovered);
    }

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

    private async Task<PairWorkset> ArrangeAsync<TContext>(
        GraphTestResources resources,
        string target,
        bool cancelAfterCurrent,
        CancellationToken cancellationToken
    )
        where TContext : PairContext
    {
        var database = resources.Own(
            await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false));

        var installed = typeof(TContext) == typeof(PairInstalledContext);
        var probe = new PairProbe(database.Target, installed);
        var host = database.CreateContext<TContext>(options =>
        {
            PairContext context = installed
                ? new PairInstalledContext(options, probe)
                : new PairTemporaryContext(options, probe);

            return (TContext)context;
        });

        resources.Own(host);
        await host.Database.EnsureCreatedAsync(cancellationToken);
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

        await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, cancellationToken);
        host.ChangeTracker.Clear();
        var transaction = resources.Own(
            await host.Database.BeginTransactionAsync(
                ProviderTarget.MutationIsolation,
                cancellationToken));

        var graph = host
            .Graph<PairGraph>()
            .InGraph(1L);

        var aliasExists = await host
            .Set<PairNode>()
            .AnyAsync(row => row.Graph == 1 && row.Key == "ALPHA", cancellationToken);

        var cancellation = resources.OwnSynchronous(CancellationTokenSource.CreateLinkedTokenSource(cancellationToken));
        probe.CancelAfterCurrent = cancelAfterCurrent
            ? cancellation
            : null;

        probe.Enabled = true;

        return new PairWorkset(host, probe, transaction, graph, aliasExists, cancellation);
    }

    private static void AssertNativeFrontier(
        PairProbe probe
    )
    {
        Assert.True(probe.CurrentReads > 0);
        Assert.True(probe.ObservedAllRoles);
        Assert.True(probe.ObservedSeed);
    }

    private static void AssertReleased(
        PairWorkset workset,
        long remaining,
        long recovered
    )
    {
        Assert.Equal(0L, remaining);
        Assert.Equal(10L, recovered);
        Assert.Empty(workset.Host.ChangeTracker.Entries());
        Assert.Same(workset.Transaction, workset.Host.Database.CurrentTransaction);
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

    /// <summary>Holds one seeded pair graph whose native frontier the test is about to exercise.</summary>
    private sealed record PairWorkset(
        PairContext Host,
        PairProbe Probe,
        IDbContextTransaction Transaction,
        GraphScope<long, string, long> Graph,
        bool AliasExists,
        CancellationTokenSource Cancellation
    )
    {
        internal Task<long> RemainingAsync(
            CancellationToken cancellationToken
        ) => Probe.CountRemainingAsync(
            Host.Database.GetDbConnection(),
            Transaction.GetDbTransaction(),
            cancellationToken);

        internal Task<long> RecoveredAsync(
            CancellationToken cancellationToken
        ) => Host
            .Set<PairNode>()
            .AsNoTracking()
            .LongCountAsync(cancellationToken: cancellationToken);
    }
}
