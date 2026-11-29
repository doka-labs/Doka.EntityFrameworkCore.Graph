namespace Doka.Graph.Providers.Tests;

/// <summary>Compares actual native structural candidates with their public reference under one Host view.</summary>
public sealed partial class ProviderStructuralComparisonTests
{
    private readonly ProviderDatabaseFixture _fixture;
    private readonly ITestOutputHelper _output;

    public ProviderStructuralComparisonTests(
        ProviderDatabaseFixture fixture,
        ITestOutputHelper output
    )
    {
        _fixture = fixture;
        _output = output;
    }

    /// <summary>Retains both workspace lifetimes for canonical layout and both source candidates.</summary>
    public static TheoryData<string, bool, string> Cases
    {
        get
        {
            var cases = new TheoryData<string, bool, string>();

            var targets = ProviderTarget.Selected();

            // WHY: Keep the selected IReadOnlyList indexed while expanding its targets into theory cases in selection
            // order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                var target = targets[index];

                foreach (var installed in new[] { false, true })
                {
                    foreach (var strategy in new[] { "discovery", "bidirectional", "prefetch" })
                    {
                        cases.Add(target.Alias, installed, strategy);
                    }
                }
            }

            return cases;
        }
    }

    /// <summary>Checks duplicate/cyclic literal answers, original paths and native cleanup.</summary>
    [Theory(Explicit = true)]
    [Trait("Lane", "Comparison")]
    [MemberData(nameof(Cases))]
    public Task ExerciseAsync_NativeCandidates_PreservePublicAnswersAndActualWorkspaceOwnership(
        string target,
        bool installed,
        string strategy
    ) => installed
        ? ExerciseAsync<PairInstalledContext>(target, true, strategy, TestContext.Current.CancellationToken)
        : ExerciseAsync<PairTemporaryContext>(target, false, strategy, TestContext.Current.CancellationToken);

    private async Task ExerciseAsync<TContext>(
        string target,
        bool installed,
        string strategy,
        CancellationToken cancellationToken
    )
        where TContext : PairContext
    {
        // Arrange
        var localCancellationToken = cancellationToken;
        await using var database = await _fixture.CreateAsync(target, localCancellationToken, initializeSchema: false);
        var cleanup = new PairProbe(database.Target, installed);
        await using var native = await ProviderNativeCommandProbe.OpenAsync(database, localCancellationToken);
        var commands = new CandidateCommands();
        await using var host = database.CreateContext<TContext>(
            options =>
            {
                var observed = new DbContextOptionsBuilder(options).AddInterceptors(commands)
                    .Options;

                PairContext context = installed
                    ? new PairInstalledContext(observed, cleanup)
                    : new PairTemporaryContext(observed, cleanup);

                return (TContext)context;
            },
            sharedConnection: native.Connection);

        await host.Database.EnsureCreatedAsync(localCancellationToken);
        host.Add(new PairInstance { Id = 1 });

        for (var index = 0; index < PairContext.Keys.Length; index++)
        {
            host.Add(
                new PairNode
                {
                    Graph = 1,
                    StorageId = index + 1,
                    Key = PairContext.Keys[index],
                });
        }

        host.AddRange(
            Edge(11, "alpha", "beta"),
            Edge(12, "alpha", "beta"),
            Edge(13, "alpha", "gamma"),
            Edge(14, "beta", "delta"),
            Edge(15, "gamma", "delta"),
            Edge(16, "delta", "alpha"));

        await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, localCancellationToken);
        host.ChangeTracker.Clear();
        await using var transaction =
            await host.Database.BeginTransactionAsync(database.Target.ReadIsolation, localCancellationToken);

        var graph = host
            .Graph<PairGraph>()
            .InGraph(1L)
            .Structural();

        var referenceCounters = new GraphExecutionObservations();
        var candidateCounters = new GraphExecutionObservations();
        var reference = graph.WithQueryOptions(
            Options(
                new GraphAlgorithmOptions
                {
                    StructuralObservations = referenceCounters,
                }));

        var algorithms = GraphComparisonChoices.Structural(strategy, candidateCounters);
        var candidate = graph.WithQueryOptions(Options(algorithms));
        commands.Enabled = true;

        // Act
        var referenceNativeStart = native.Capture();
        var first = await reference.CanReachAsync("alpha", "delta", localCancellationToken);
        var referenceNative = native
            .Capture()
            .Since(referenceNativeStart);

        var referenceCommands = commands.Drain();
        var candidateNativeStart = native.Capture();
        var second = await candidate.CanReachAsync("alpha", "delta", localCancellationToken);
        var candidateNative = native
            .Capture()
            .Since(candidateNativeStart);

        var candidateCommands = commands.Drain();
        var path = await graph
            .WithQueryOptions(Options(algorithms with { StructuralObservations = null }))
            .PathsBetween("alpha", "delta")
            .ShortestAsync(localCancellationToken);

        var absent = await graph
            .WithQueryOptions(Options(algorithms with { StructuralObservations = null }))
            .CanReachAsync("alpha", "omega", localCancellationToken);

        commands.Enabled = false;
        var residue = await cleanup.CountRemainingAsync(
            host.Database.GetDbConnection(),
            transaction.GetDbTransaction(),
            localCancellationToken);

        var referenceSnapshot = referenceCounters.Capture();
        var candidateSnapshot = candidateCounters.Capture();

        // Assert
        Assert.True(first);
        Assert.True(second);
        Assert.False(absent);
        Assert.Equal(2, path.Path!.Count);
        Assert.Equal("alpha", path.Path.Start.Key);
        Assert.Equal("delta", path.Path.End.Key);
        Assert.All(
            path.Path,
            step => Assert.Contains(
                step.Edge.Key,
                new long[]
                {
                    11,
                    12,
                    13,
                    14,
                    15,
                }));

        Assert.True(referenceSnapshot.IsValid);
        Assert.True(candidateSnapshot.IsValid);
        Assert.Equal(0, referenceSnapshot.ObservedRetained);
        Assert.Equal(0, candidateSnapshot.ObservedRetained);
        Assert.Equal(0, residue);
        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.Empty(host.ChangeTracker.Entries());

        if (strategy == "discovery")
        {
            Assert.DoesNotContain(
                candidateCommands,
                command => command.Sql.Contains(
                        "dg_pair_current_",
                        StringComparison.Ordinal)
                    || command.Sql.Contains("dg_pair_next_", StringComparison.Ordinal));

            Assert.Contains(
                candidateCommands,
                command => command.Sql.Contains(
                    installed
                        ? "PairWorkVisited"
                        : "dg_pair_visited_",
                    StringComparison.Ordinal));
        }

        if (strategy == "prefetch")
        {
            var gamma = Array.FindIndex(candidateCommands, command => command.Values.Contains("gamma"));
            var beta = Array.FindIndex(candidateCommands, command => command.Values.Contains("beta"));
            Assert.True(
                gamma >= 0 && beta >= 0 && gamma < beta,
                "The future gamma source must actually be read before the demanded beta source.");

            Assert.True(
                candidateSnapshot.Capacity(GraphObservationStorage.StructuralPrefetchRows)
                    .Peak
                > 0);
        }

        _output.WriteLine(
            JsonSerializer.Serialize(
                new
                {
                    Comparison = strategy,
                    Target = target,
                    Installed = installed,
                    Graph = new
                    {
                        Nodes = 5,
                        Originals = 6,
                        Parallel = 1,
                        Cyclic = true,
                    },
                    Reference = new
                    {
                        Commands = referenceCommands.Length,
                        SqlCharacters = referenceCommands.Sum(c => c.Sql.Length),
                        referenceSnapshot.ObservedPeak,
                        referenceSnapshot.Acquired,
                        referenceSnapshot.Released,
                        Native = referenceNative,
                    },
                    Candidate = new
                    {
                        Commands = candidateCommands.Length,
                        SqlCharacters = candidateCommands.Sum(c => c.Sql.Length),
                        candidateSnapshot.ObservedPeak,
                        candidateSnapshot.Acquired,
                        candidateSnapshot.Released,
                        Native = candidateNative,
                    },
                    Caveat = "EF commands are a subset; Native counts include direct ADO under the stated granularity. "
                        + "DB engine memory is unmeasured.",
                }));
    }

    private static GraphQueryOptions Options(
        GraphAlgorithmOptions algorithms
    ) => new()
    {
        MaxExaminedTransitions = 10000,
        MaxRetainedSearchStates = 10000,
        Algorithms = algorithms,
    };

    private static PairEdge Edge(
        long id,
        string source,
        string target
    ) => new()
    {
        Graph = 1,
        Id = id,
        From = source,
        To = target,
    };

    internal sealed record Command(
        string Sql,
        string[] Values
    );

    internal sealed class CandidateCommands : DbCommandInterceptor
    {
        private readonly List<Command> _commands = [];
        internal bool Enabled { get; set; }
        internal CancellationTokenSource? CancelAfterVisited { get; set; }
        internal bool CanceledAfterExecution { get; private set; }

        public override ValueTask<DbDataReader> ReaderExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            DbDataReader result,
            CancellationToken cancellationToken = default
        )
        {
            if (Enabled
                && !CanceledAfterExecution
                && CancelAfterVisited is { } cancellation
                && command.CommandText.Contains("Sequence", StringComparison.Ordinal)
                && (command.CommandText.Contains("dg_pair_visited_", StringComparison.Ordinal)
                    || command.CommandText.Contains("PairWorkVisited", StringComparison.Ordinal)))
            {
                CanceledAfterExecution = true;
                cancellation.Cancel();
            }

            return ValueTask.FromResult(result);
        }

        internal Command[] Drain()
        {
            var result = _commands.ToArray();
            _commands.Clear();

            return result;
        }

        public override ValueTask<InterceptionResult<DbDataReader>>
            ReaderExecutingAsync(
                DbCommand command,
                CommandEventData eventData,
                InterceptionResult<DbDataReader> result,
                CancellationToken cancellationToken = default
            )
        {
            Record(command);

            return ValueTask.FromResult(result);
        }

        public override ValueTask<InterceptionResult<int>>
            NonQueryExecutingAsync(
                DbCommand command,
                CommandEventData eventData,
                InterceptionResult<int> result,
                CancellationToken cancellationToken = default
            )
        {
            Record(command);

            return ValueTask.FromResult(result);
        }

        private void Record(
            DbCommand command
        )
        {
            if (Enabled)
            {
                _commands.Add(
                    new Command(
                        command.CommandText,
                        command
                            .Parameters
                            .Cast<DbParameter>()
                            .Select(parameter => parameter.Value)
                            .OfType<string>()

                            // WHY: Keep this eager materialization explicit instead of using a spread.
                            // ReSharper disable once UseCollectionExpression
                            .ToArray()));
            }
        }
    }
}
