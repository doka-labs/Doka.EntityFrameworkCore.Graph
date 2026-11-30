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
    public async Task CanReachAsync_NativeCandidates_PreservePublicAnswersAndActualWorkspaceOwnership(
        string target,
        bool installed,
        string strategy
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var resources = new GraphTestResources();
        var comparison = installed
            ? await ArrangeAsync<PairInstalledContext>(resources, target, true, strategy, cancellationToken)
            : await ArrangeAsync<PairTemporaryContext>(resources, target, false, strategy, cancellationToken);

        // Act
        var observed = await CompareAsync(comparison, cancellationToken);
        _output.WriteLine(Report(comparison, observed));

        // Assert
        AssertComparison(comparison, observed);
    }

    private async Task<Comparison> ArrangeAsync<TContext>(
        GraphTestResources resources,
        string target,
        bool installed,
        string strategy,
        CancellationToken cancellationToken
    )
        where TContext : PairContext
    {
        var database = resources.Own(
            await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false));

        var cleanup = new PairProbe(database.Target, installed);
        var native = resources.Own(await ProviderNativeCommandProbe.OpenAsync(database, cancellationToken));
        var commands = new CandidateCommands();
        var host = database.CreateContext<TContext>(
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

        resources.Own(host);
        await host.Database.EnsureCreatedAsync(cancellationToken);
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

        await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, cancellationToken);
        host.ChangeTracker.Clear();
        var transaction = resources.Own(
            await host.Database.BeginTransactionAsync(database.Target.ReadIsolation, cancellationToken));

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

        return new Comparison(
            target,
            installed,
            strategy,
            host,
            cleanup,
            native,
            commands,
            transaction,
            graph,
            reference,
            candidate,
            algorithms,
            referenceCounters,
            candidateCounters);
    }

    /// <summary>Runs the reference and the candidate proof on the same native view and captures their costs.</summary>
    private static async Task<ComparisonObservation> CompareAsync(
        Comparison comparison,
        CancellationToken cancellationToken
    )
    {
        var referenceNativeStart = comparison.Native.Capture();
        var first = await comparison.Reference.CanReachAsync("alpha", "delta", cancellationToken);
        var referenceNative = comparison
            .Native
            .Capture()
            .Since(referenceNativeStart);

        var referenceCommands = comparison.Commands.Drain();
        var candidateNativeStart = comparison.Native.Capture();
        var second = await comparison.Candidate.CanReachAsync("alpha", "delta", cancellationToken);
        var candidateNative = comparison
            .Native
            .Capture()
            .Since(candidateNativeStart);

        var candidateCommands = comparison.Commands.Drain();
        var path = await comparison
            .Graph
            .WithQueryOptions(Options(comparison.Algorithms with { StructuralObservations = null }))
            .PathsBetween("alpha", "delta")
            .ShortestAsync(cancellationToken);

        var absent = await comparison
            .Graph
            .WithQueryOptions(Options(comparison.Algorithms with { StructuralObservations = null }))
            .CanReachAsync("alpha", "omega", cancellationToken);

        comparison.Commands.Enabled = false;
        var residue = await comparison.Cleanup.CountRemainingAsync(
            comparison.Host.Database.GetDbConnection(),
            comparison.Transaction.GetDbTransaction(),
            cancellationToken);

        var referenceSnapshot = comparison.ReferenceCounters.Capture();
        var candidateSnapshot = comparison.CandidateCounters.Capture();

        return new ComparisonObservation(
            first,
            second,
            path,
            absent,
            residue,
            referenceSnapshot,
            candidateSnapshot,
            referenceCommands,
            candidateCommands,
            referenceNative,
            candidateNative);
    }

    private static void AssertComparison(
        Comparison comparison,
        ComparisonObservation observed
    )
    {
        Assert.True(observed.First);
        Assert.True(observed.Second);
        Assert.False(observed.Absent);
        Assert.Equal(2, observed.Path.Path!.Count);
        Assert.Equal("alpha", observed.Path.Path.Start.Key);
        Assert.Equal("delta", observed.Path.Path.End.Key);
        Assert.All(
            observed.Path.Path,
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

        Assert.True(observed.ReferenceSnapshot.IsValid);
        Assert.True(observed.CandidateSnapshot.IsValid);
        Assert.Equal(0, observed.ReferenceSnapshot.ObservedRetained);
        Assert.Equal(0, observed.CandidateSnapshot.ObservedRetained);
        Assert.Equal(0, observed.Residue);
        Assert.Same(comparison.Transaction, comparison.Host.Database.CurrentTransaction);
        Assert.Empty(comparison.Host.ChangeTracker.Entries());

        if (comparison.Strategy == "discovery")
        {
            Assert.DoesNotContain(
                observed.CandidateTrace,
                command => command.Sql.Contains(
                        "dg_pair_current_",
                        StringComparison.Ordinal)
                    || command.Sql.Contains("dg_pair_next_", StringComparison.Ordinal));

            Assert.Contains(
                observed.CandidateTrace,
                command => command.Sql.Contains(
                    comparison.Installed
                        ? "PairWorkVisited"
                        : "dg_pair_visited_",
                    StringComparison.Ordinal));
        }

        if (comparison.Strategy == "prefetch")
        {
            var gamma = Array.FindIndex(observed.CandidateTrace, command => command.Values.Contains("gamma"));
            var beta = Array.FindIndex(observed.CandidateTrace, command => command.Values.Contains("beta"));
            Assert.True(
                gamma >= 0 && beta >= 0 && gamma < beta,
                "The future gamma source must actually be read before the demanded beta source.");

            Assert.True(
                observed.CandidateSnapshot.Capacity(GraphObservationStorage.StructuralPrefetchRows)
                    .Peak
                > 0);
        }
    }

    private static string Report(
        Comparison comparison,
        ComparisonObservation observed
    ) => JsonSerializer.Serialize(
        new
        {
            Comparison = comparison.Strategy,
            comparison.Target,
            comparison.Installed,
            Graph = new
            {
                Nodes = 5,
                Originals = 6,
                Parallel = 1,
                Cyclic = true,
            },
            Reference = new
            {
                Commands = observed.ReferenceTrace.Length,
                SqlCharacters = observed.ReferenceTrace.Sum(c => c.Sql.Length),
                observed.ReferenceSnapshot.ObservedPeak,
                observed.ReferenceSnapshot.Acquired,
                observed.ReferenceSnapshot.Released,
                Native = observed.ReferenceNative,
            },
            Candidate = new
            {
                Commands = observed.CandidateTrace.Length,
                SqlCharacters = observed.CandidateTrace.Sum(c => c.Sql.Length),
                observed.CandidateSnapshot.ObservedPeak,
                observed.CandidateSnapshot.Acquired,
                observed.CandidateSnapshot.Released,
                Native = observed.CandidateNative,
            },
            Caveat =
                "EF comparison.Commands are a subset; Native counts include direct ADO under the stated granularity. "
                + "DB engine memory is unmeasured.",
        });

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

    /// <summary>Holds one seeded pair graph with its reference and candidate proof configurations.</summary>
    private sealed record Comparison(
        string Target,
        bool Installed,
        string Strategy,
        PairContext Host,
        PairProbe Cleanup,
        ProviderNativeCommandProbe Native,
        CandidateCommands Commands,
        IDbContextTransaction Transaction,
        GraphScope<long, string, long> Graph,
        GraphScope<long, string, long> Reference,
        GraphScope<long, string, long> Candidate,
        GraphAlgorithmOptions Algorithms,
        GraphExecutionObservations ReferenceCounters,
        GraphExecutionObservations CandidateCounters
    );

    /// <summary>Holds the answers, counters and command traces of one comparison run.</summary>
    private sealed record ComparisonObservation(
        bool First,
        bool Second,
        GraphPathResult<long, string, long> Path,
        bool Absent,
        long Residue,
        GraphExecutionObservations.Snapshot ReferenceSnapshot,
        GraphExecutionObservations.Snapshot CandidateSnapshot,
        Command[] ReferenceTrace,
        Command[] CandidateTrace,
        ProviderNativeCommandProbe.Sample ReferenceNative,
        ProviderNativeCommandProbe.Sample CandidateNative
    );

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
