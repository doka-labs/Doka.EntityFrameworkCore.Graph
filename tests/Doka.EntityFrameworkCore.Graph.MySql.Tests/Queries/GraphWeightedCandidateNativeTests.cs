namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Compares actual public native weighted consumers under one qualified Host read view.</summary>
public sealed class GraphWeightedCandidateNativeTests
{
    private readonly GraphDatabaseFixture _fixture;
    private readonly ITestOutputHelper _output;

    public GraphWeightedCandidateNativeTests(
        GraphDatabaseFixture fixture,
        ITestOutputHelper output
    )
    {
        _fixture = fixture;
        _output = output;
    }

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>
    /// Preserves native exact results, relevance, witness identity and owned cleanup for every candidate.
    /// </summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task WithQueryOptions_QualifiedCandidates_KeepNativeCostHopAndRelevantCycleContracts(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            GraphCostExecutionTests.Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await host.Database.ExecuteSqlRawAsync(
            "INSERT INTO `CostNodes` (`Id`) VALUES (1),(2),(3),(4)",
            cancellationToken);

        await host.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO `CostEdges` (`Id`,`FromId`,`ToId`,`LongCost`,`DecimalCost`,`SignedLong`,
            `SignedDecimal`)
            VALUES (1,1,2,9,9,5,5),(2,2,4,3,0.2,0,0),(3,1,4,5,0.3,5,5),(4,1,3,1,0.05,0,0),(5,3,3,1,1,-1,-1),
            (6,3,2,1,0.05,0,0)
            """,
            cancellationToken);

        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var results =
            new List<(GraphCostPathResult<long, long, long, long> Integer,
                GraphCostPathResult<long, long, long, decimal> Fraction, GraphSignedCostResult<long, long, long, long>
                Finite, GraphSignedCostResult<long, long, long, long> Cycle, int Commands, int Strategy)>();

        List<GraphExecutionObservations.Snapshot> ownerReports = [];
        List<GraphExecutionObservations.Snapshot> indexedReports = [];

        // Act
        foreach (var selected in new[]
            {
                0,
                1,
                2,
                4,
                5,
                6,
                8,
                12,
                16,
                20,
                24,
                28,
            })
        {
            var scope = host
                .Graph<GraphCostExecutionTests.CostGraph>()
                .InGraph(7L)
                .Structural()
                .WithQueryOptions(
                    new GraphQueryOptions
                    {
                        Algorithms = GraphComparisonChoices.Costs((GraphCostSearchStrategy)selected),
                    });

            using var observation = database.Probe.Observe();
            var owners = new GraphExecutionObservations();
            var diagnostics = new GraphCostDiagnostics { Observations = owners };
            var observed = scope.WithQueryOptions(
                new GraphQueryOptions
                {
                    Algorithms = GraphComparisonChoices.Costs((GraphCostSearchStrategy)selected) with
                    {
                        CostDiagnostics = diagnostics,
                    },
                });

            var integer = await observed
                .WithCosts(GraphCosts.Int64("cost.long"))
                .PathsBetween(1, 4)
                .MinimumAsync(cancellationToken);

            var ownerReport = owners.Capture();
            ownerReports.Add(ownerReport);

            if ((selected & (int)GraphCostSearchStrategy.IndexedFrontier) != 0)
            {
                indexedReports.Add(ownerReport);
            }

            var fraction = await scope
                .WithCosts(GraphCosts.Decimal("cost.decimal"))
                .PathsBetween(1, 4)
                .MinimumAsync(cancellationToken);

            var finite = await scope
                .WhereTraversalEdges(edge => edge.Key != 6)
                .WithCosts(GraphCosts.SignedInt64("cost.signed.long"))
                .PathsBetween(1, 4)
                .MinimumAsync(cancellationToken);

            var cycle = await scope
                .WithCosts(GraphCosts.SignedInt64("cost.signed.long"))
                .PathsBetween(1, 3)
                .MinimumAsync(cancellationToken);

            results.Add((integer, fraction, finite, cycle, database.Probe.Commands.Count, selected));
            _output.WriteLine(
                JsonSerializer.Serialize(
                    new
                    {
                        target,
                        strategy = ((GraphCostSearchStrategy)selected).ToString(),
                        commands = database.Probe.Commands.Count,
                        diagnostics.ExactValueBytes,
                        diagnostics.LabelPayloadBytes,
                        diagnostics.PriorityBytes,
                        ownerReport.ObservedPeak,
                        capacities = ownerReport.Capacities.ToArray(),
                        originalNodes = 4,
                        originalEdges = 6,
                        persistentDerivedRows = 0,
                        frontierInsertions = ownerReport.Work(GraphObservationMetric.WeightedFrontierInsertions),
                        frontierUpdates = ownerReport.Work(GraphObservationMetric.WeightedFrontierReplacements),
                        note = "one Host RepeatableRead view; no candidate index maintenance or rebuild storage",
                    }));
        }

        // Assert
        // WHY: Assert the captured native weighted results in their configured candidate order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < results.Count; index++)
        {
            var result = results[index];
            Assert.Equal(5L, result.Integer.Path!.Cost);
            Assert.Equal(
                3L,
                Assert.Single(result.Integer.Path.Path)
                    .Edge.Key);

            Assert.Equal(0.3m, result.Fraction.Path!.Cost);
            Assert.Equal(
                3L,
                Assert.Single(result.Fraction.Path.Path)
                    .Edge.Key);

            Assert.Equal(GraphSignedCostOutcome.Found, result.Finite.Outcome);
            Assert.Equal(5L, result.Finite.Path!.Cost);
            Assert.Equal(
                3L,
                Assert.Single(result.Finite.Path.Path)
                    .Edge.Key);

            Assert.Equal(GraphSignedCostOutcome.NoFiniteMinimum, result.Cycle.Outcome);
            Assert.Null(result.Cycle.Path);
            Assert.True(result.Commands > 0);
        }

        // WHY: Assert each captured owner report before releasing the shared host context.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < ownerReports.Count; index++)
        {
            var report = ownerReports[index];
            Assert.True(report.IsValid);
            Assert.Equal(0, report.ObservedRetained);
            Assert.All(report.Capacities.ToArray(), capacity => Assert.Equal(0, capacity.Current));
        }

        Assert.Empty(host.ChangeTracker.Entries());
        Assert.All(
            indexedReports,
            report => Assert.True(report.Work(GraphObservationMetric.WeightedFrontierReplacements) > 0));

        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }
}
