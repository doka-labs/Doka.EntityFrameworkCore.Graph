namespace Doka.Graph.Providers.Tests;

/// <summary>Qualifies weighted candidates through the same public native provider consumers.</summary>
public sealed class ProviderWeightedCandidateTests
{
    private static readonly int[] s_candidates = [0, 1, 2, 4, 5, 6, 8, 12, 16, 20, 24, 28];

    private readonly ProviderDatabaseFixture _fixture;
    private readonly ITestOutputHelper _output;

    public ProviderWeightedCandidateTests(
        ProviderDatabaseFixture fixture,
        ITestOutputHelper output
    )
    {
        _fixture = fixture;
        _output = output;
    }

    /// <summary>Compares exact values, hops, signed relevance and native owned cleanup in one Host view.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task WithQueryOptions_Candidates_PreservePublicNativeWeightedContracts(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        await using var native = await ProviderNativeCommandProbe.OpenAsync(database, cancellationToken);
        var commands = new ProviderStructuralComparisonTests.CandidateCommands();
        await using var host = CreateHost(database, native, commands);

        await ProviderSeed.InitializeAsync(host, cancellationToken, WeightedEdges());

        await using var transaction = await host.Database.BeginTransactionAsync(
            database.Target.ReadIsolation,
            cancellationToken);

        var results =
            new List<(GraphCostPathResult<long, long, long, long> Integer,
                GraphCostPathResult<long, long, long, decimal> Fraction, GraphSignedCostResult<long, long, long, long>
                Finite, GraphSignedCostResult<long, long, long, long> Cycle)>();

        List<GraphExecutionObservations.Snapshot> ownerReports = [];
        List<GraphExecutionObservations.Snapshot> indexedReports = [];

        commands.Enabled = true;

        // Act
        foreach (var candidate in s_candidates)
        {
            var scope = ProviderSeed
                .Scope(host)
                .WithQueryOptions(
                    new GraphQueryOptions
                    {
                        Algorithms = GraphComparisonChoices.Costs((GraphCostSearchStrategy)candidate),
                    });

            var nativeStart = native.Capture();
            var owners = new GraphExecutionObservations();
            var diagnostics = new GraphCostDiagnostics { Observations = owners };
            var observed = ObservedScope(scope, candidate, diagnostics);

            var integer = await observed
                .WithCosts(ProviderGraph.Cost)
                .PathsBetween(1, 4)
                .MinimumAsync(cancellationToken);

            var ownerReport = owners.Capture();
            ownerReports.Add(ownerReport);

            if ((candidate & (int)GraphCostSearchStrategy.IndexedFrontier) != 0)
            {
                indexedReports.Add(ownerReport);
            }

            var fraction = await scope
                .WithCosts(ProviderGraph.Fare)
                .PathsBetween(1, 4)
                .MinimumAsync(cancellationToken);

            var finite = await scope
                .WhereTraversalEdges(edge => edge.Key != 16)
                .WithCosts(ProviderGraph.Balance)
                .PathsBetween(1, 4)
                .MinimumAsync(cancellationToken);

            var cycle = await scope
                .WithCosts(ProviderGraph.Balance)
                .PathsBetween(1, 3)
                .MinimumAsync(cancellationToken);

            var nativeReport = native
                .Capture()
                .Since(nativeStart);

            var efCommands = commands.Drain();
            results.Add((integer, fraction, finite, cycle));
            WriteCandidateReport(target, candidate, efCommands.Length, nativeReport, diagnostics, ownerReport);
        }

        commands.Enabled = false;

        // Assert
        AssertCostResults(results);
        AssertOwnerReports(ownerReports);
        Assert.Empty(host.ChangeTracker.Entries());
        Assert.All(
            indexedReports,
            report => Assert.True(report.Work(GraphObservationMetric.WeightedFrontierReplacements) > 0));

        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    private static ProviderContext CreateHost(
        ProviderDatabase database,
        ProviderNativeCommandProbe native,
        ProviderStructuralComparisonTests.CandidateCommands commands
    ) => database.CreateContext<ProviderContext>(
        options => new ProviderContext(
            new DbContextOptionsBuilder<ProviderContext>(options).AddInterceptors(commands)
                .Options),
        sharedConnection: native.Connection);

    /// <summary>Builds a costlier two-hop route, a cheaper direct edge and a negative self-loop at node 3.</summary>
    private static ProviderEdge[] WeightedEdges() =>
    [
        ProviderSeed.Edge(11, 1, 2, 9, 9m, balance: 5),
        ProviderSeed.Edge(12, 2, 4, 3, 0.2m, balance: 0),
        ProviderSeed.Edge(13, 1, 4, 5, 0.3m, balance: 5),
        ProviderSeed.Edge(14, 1, 3, 1, 0.05m, balance: 0),
        ProviderSeed.Edge(15, 3, 3, balance: -1),
        ProviderSeed.Edge(16, 3, 2, 1, 0.05m, balance: 0),
    ];

    private static GraphScope<long, long, long> ObservedScope(
        GraphScope<long, long, long> scope,
        int candidate,
        GraphCostDiagnostics diagnostics
    ) => scope.WithQueryOptions(
        new GraphQueryOptions
        {
            Algorithms = GraphComparisonChoices.Costs((GraphCostSearchStrategy)candidate) with
            {
                CostDiagnostics = diagnostics,
            },
        });

    private void WriteCandidateReport(
        string target,
        int candidate,
        int efCommands,
        ProviderNativeCommandProbe.Sample nativeReport,
        GraphCostDiagnostics diagnostics,
        GraphExecutionObservations.Snapshot ownerReport
    ) => _output.WriteLine(
        JsonSerializer.Serialize(
            new
            {
                target,
                strategy = ((GraphCostSearchStrategy)candidate).ToString(),
                EfCommands = efCommands,
                Native = nativeReport,
                diagnostics.ExactValueBytes,
                diagnostics.LabelPayloadBytes,
                diagnostics.PriorityBytes,
                ownerReport.ObservedPeak,
                capacities = ownerReport.Capacities.ToArray(),
                originalNodes = 6,
                originalEdges = 6,
                unchangedDerivedAdjacency = true,
                frontierInsertions = ownerReport.Work(GraphObservationMetric.WeightedFrontierInsertions),
                frontierUpdates = ownerReport.Work(GraphObservationMetric.WeightedFrontierReplacements),
            }));

    private static void AssertCostResults(
        List<(GraphCostPathResult<long, long, long, long> Integer, GraphCostPathResult<long, long, long, decimal>
            Fraction, GraphSignedCostResult<long, long, long, long> Finite,
            GraphSignedCostResult<long, long, long, long> Cycle)> results
    )
    {
        // WHY: Check each indexed result as a complete integer and decimal contract pair.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < results.Count; index++)
        {
            var result = results[index];
            Assert.Equal(5L, result.Integer.Path!.Cost);
            Assert.Equal(
                13L,
                Assert.Single(result.Integer.Path.Path)
                    .Edge.Key);

            Assert.Equal(0.3m, result.Fraction.Path!.Cost);
            Assert.Equal(
                13L,
                Assert.Single(result.Fraction.Path.Path)
                    .Edge.Key);

            Assert.Equal(GraphSignedCostOutcome.Found, result.Finite.Outcome);
            Assert.Equal(5L, result.Finite.Path!.Cost);
            Assert.Equal(
                13L,
                Assert.Single(result.Finite.Path.Path)
                    .Edge.Key);

            Assert.Equal(GraphSignedCostOutcome.NoFiniteMinimum, result.Cycle.Outcome);
            Assert.Null(result.Cycle.Path);
        }
    }

    private static void AssertOwnerReports(
        List<GraphExecutionObservations.Snapshot> ownerReports
    )
    {
        // WHY: Check each indexed ownership report after the corresponding candidate operation finishes.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < ownerReports.Count; index++)
        {
            var report = ownerReports[index];
            Assert.True(report.IsValid);
            Assert.Equal(0, report.ObservedRetained);
            Assert.All(report.Capacities.ToArray(), capacity => Assert.Equal(0, capacity.Current));
        }
    }
}
