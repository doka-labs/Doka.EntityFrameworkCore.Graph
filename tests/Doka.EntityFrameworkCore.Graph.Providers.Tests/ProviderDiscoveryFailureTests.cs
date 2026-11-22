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

    /// <summary>Exercises both storage lifetimes and failure boundaries on each native target.</summary>
    public static TheoryData<string, bool, bool> Cases
    {
        get
        {
            var cases = new TheoryData<string, bool, bool>();

            var targets = ProviderTarget.Selected();

            // WHY: Keep the selected IReadOnlyList indexed while expanding its targets into theory cases in selection
            // order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                var target = targets[index];

                foreach (var installed in new[] { false, true })
                {
                    cases.Add(target.Alias, installed, false);
                    cases.Add(target.Alias, installed, true);
                }
            }

            return cases;
        }
    }

    /// <summary>Preserves cancellation and undecided budget outcomes while releasing native state.</summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public Task ExerciseAsync_FailedProofs_ReleaseTheActualCanonicalNativeRelation(
        string target,
        bool installed,
        bool cancel
    ) => installed
        ? ExerciseAsync<PairInstalledContext>(target, true, cancel, TestContext.Current.CancellationToken)
        : ExerciseAsync<PairTemporaryContext>(target, false, cancel, TestContext.Current.CancellationToken);

    private async Task ExerciseAsync<TContext>(
        string target,
        bool installed,
        bool cancel,
        CancellationToken cancellationToken
    )
        where TContext : PairContext
    {
        // Arrange
        var localCancellationToken = cancellationToken;
        await using var database = await _fixture.CreateAsync(target, localCancellationToken, initializeSchema: false);
        var cleanup = new PairProbe(database.Target, installed);
        var commands = new ProviderStructuralComparisonTests.CandidateCommands();
        await using var host = database.CreateContext<TContext>(options =>
        {
            var observed = new DbContextOptionsBuilder(options).AddInterceptors(commands)
                .Options;

            PairContext context = installed
                ? new PairInstalledContext(observed, cleanup)
                : new PairTemporaryContext(observed, cleanup);

            return (TContext)context;
        });

        await host.Database.EnsureCreatedAsync(localCancellationToken);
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

        await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, localCancellationToken);
        host.ChangeTracker.Clear();
        await using var transaction =
            await host.Database.BeginTransactionAsync(database.Target.ReadIsolation, localCancellationToken);

        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(localCancellationToken);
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

        GraphReachabilityExploration? exploration = null;

        // Act
        var failure = await Record.ExceptionAsync(() => graph.CanReachAsync("alpha", "omega", cancellation.Token));

        if (!cancel)
        {
            exploration = await graph
                .ReachabilityBetween("alpha", "omega")
                .ExploreAsync(localCancellationToken);
        }

        commands.Enabled = false;
        var residue = await cleanup.CountRemainingAsync(
            host.Database.GetDbConnection(),
            transaction.GetDbTransaction(),
            localCancellationToken);

        var population = await host
            .Set<PairNode>()
            .AsNoTracking()
            .LongCountAsync(cancellationToken: localCancellationToken);

        // Assert
        Assert.Equal(0, residue);
        Assert.Equal(3, population);
        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.Empty(host.ChangeTracker.Entries());

        if (cancel)
        {
            Assert.IsType<OperationCanceledException>(failure, exactMatch: false);
            Assert.True(commands.CanceledAfterExecution);
        }
        else
        {
            Assert.Equal(
                GraphBudgetKind.ExaminedTransitions,
                Assert.IsType<GraphBudgetExceededException>(failure)
                    .Budget);

            Assert.Null(exploration!.IsReachable);
            Assert.Equal(GraphStopReason.TransitionLimit, exploration.StopReason);
        }
    }
}
