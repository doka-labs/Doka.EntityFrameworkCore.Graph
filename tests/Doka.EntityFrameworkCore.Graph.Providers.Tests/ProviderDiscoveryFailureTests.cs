namespace Doka.Graph.Providers.Tests;

/// <summary>Checks native canonical-state cleanup after exhausted proofs and reader cancellation.</summary>
public sealed class ProviderDiscoveryFailureTests
{
    private readonly ProviderDatabaseFixture _fixture;

    public ProviderDiscoveryFailureTests(
        ProviderDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Exercises both storage lifetimes on each native target.</summary>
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

    /// <summary>Preserves caller cancellation after a native execution while releasing native state.</summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task CanReachAsync_CanceledAfterNativeExecution_ReleasesTheActualCanonicalNativeRelation(
        string target,
        bool installed
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var resources = new GraphTestResources();
        var discovery = installed
            ? await ArrangeAsync<PairInstalledContext>(resources, target, true, true, cancellationToken)
            : await ArrangeAsync<PairTemporaryContext>(resources, target, false, true, cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(() =>
            discovery.Graph.CanReachAsync("alpha", "omega", discovery.Cancellation.Token));

        discovery.Commands.Enabled = false;
        var residue = await discovery.RemainingAsync(cancellationToken);
        var population = await discovery.PopulationAsync(cancellationToken);

        // Assert
        Assert.IsType<OperationCanceledException>(failure, exactMatch: false);
        Assert.True(discovery.Commands.CanceledAfterExecution);
        AssertReleased(discovery, residue, population);
    }

    /// <summary>Reports an undecided budget outcome for proof and exploration while releasing native state.</summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task CanReachAsync_ExhaustedTransitionBudget_ReleasesTheActualCanonicalNativeRelation(
        string target,
        bool installed
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var resources = new GraphTestResources();
        var discovery = installed
            ? await ArrangeAsync<PairInstalledContext>(resources, target, true, false, cancellationToken)
            : await ArrangeAsync<PairTemporaryContext>(resources, target, false, false, cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(() =>
            discovery.Graph.CanReachAsync("alpha", "omega", discovery.Cancellation.Token));

        var exploration = await discovery
            .Graph
            .ReachabilityBetween("alpha", "omega")
            .ExploreAsync(cancellationToken);

        discovery.Commands.Enabled = false;
        var residue = await discovery.RemainingAsync(cancellationToken);
        var population = await discovery.PopulationAsync(cancellationToken);

        // Assert
        Assert.Equal(
            GraphBudgetKind.ExaminedTransitions,
            Assert.IsType<GraphBudgetExceededException>(failure)
                .Budget);

        Assert.Null(exploration.IsReachable);
        Assert.Equal(GraphStopReason.TransitionLimit, exploration.StopReason);
        AssertReleased(discovery, residue, population);
    }

    private async Task<Discovery> ArrangeAsync<TContext>(
        GraphTestResources resources,
        string target,
        bool installed,
        bool cancel,
        CancellationToken cancellationToken
    )
        where TContext : PairContext
    {
        var database = resources.Own(
            await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false));

        var cleanup = new PairProbe(database.Target, installed);
        var commands = new ProviderStructuralComparisonTests.CandidateCommands();
        var host = database.CreateContext<TContext>(options =>
        {
            var observed = new DbContextOptionsBuilder(options).AddInterceptors(commands)
                .Options;

            PairContext context = installed
                ? new PairInstalledContext(observed, cleanup)
                : new PairTemporaryContext(observed, cleanup);

            return (TContext)context;
        });

        resources.Own(host);
        await host.Database.EnsureCreatedAsync(cancellationToken);
        host.Add(new PairInstance { Id = 1 });
        host.AddRange(
            new PairNode
            {
                Graph = 1,
                StorageId = 1,
                Key = "alpha",
            },
            new PairNode
            {
                Graph = 1,
                StorageId = 2,
                Key = "beta",
            },
            new PairNode
            {
                Graph = 1,
                StorageId = 3,
                Key = "omega",
            });

        host.Add(
            new PairEdge
            {
                Graph = 1,
                Id = 1,
                From = "alpha",
                To = "beta",
            });

        await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, cancellationToken);
        host.ChangeTracker.Clear();
        var transaction = resources.Own(
            await host.Database.BeginTransactionAsync(database.Target.ReadIsolation, cancellationToken));

        var cancellation = resources.OwnSynchronous(CancellationTokenSource.CreateLinkedTokenSource(cancellationToken));
        commands.CancelAfterVisited = cancel
            ? cancellation
            : null;

        commands.Enabled = true;
        var graph = host
            .Graph<PairGraph>()
            .InGraph(1L)
            .Structural()
            .WithQueryOptions(
                new GraphQueryOptions
                {
                    MaxExaminedTransitions = cancel
                        ? 1000
                        : 0,
                    MaxRetainedSearchStates = 1000,
                    Algorithms = new GraphAlgorithmOptions { DiscoveryRoundWorkset = true },
                });

        return new Discovery(host, cleanup, commands, transaction, cancellation, graph);
    }

    private static void AssertReleased(
        Discovery discovery,
        long residue,
        long population
    )
    {
        Assert.Equal(0, residue);
        Assert.Equal(3, population);
        Assert.Same(discovery.Transaction, discovery.Host.Database.CurrentTransaction);
        Assert.Empty(discovery.Host.ChangeTracker.Entries());
    }

    /// <summary>Holds one seeded pair graph whose native discovery is about to fail.</summary>
    private sealed record Discovery(
        PairContext Host,
        PairProbe Cleanup,
        ProviderStructuralComparisonTests.CandidateCommands Commands,
        IDbContextTransaction Transaction,
        CancellationTokenSource Cancellation,
        GraphScope<long, string, long> Graph
    )
    {
        internal Task<long> RemainingAsync(
            CancellationToken cancellationToken
        ) => Cleanup.CountRemainingAsync(
            Host.Database.GetDbConnection(),
            Transaction.GetDbTransaction(),
            cancellationToken);

        internal Task<long> PopulationAsync(
            CancellationToken cancellationToken
        ) => Host
            .Set<PairNode>()
            .AsNoTracking()
            .LongCountAsync(cancellationToken: cancellationToken);
    }
}
