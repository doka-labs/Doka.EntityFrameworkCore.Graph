namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphJourneyNativeTests
{
    /// <summary>Combines both optima with actual waiting, profile, availability and repeated-node inputs.</summary>
    public static TheoryData<string, string, bool> ReductionComparisonCases
    {
        get
        {
            var cases = new TheoryData<string, string, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var scenario in new[]
                    {
                        "ties",
                        "waiting",
                        "revisit",
                        "affine",
                        "nonfifo",
                        "throughout",
                        "override",
                        "transfer",
                        "maximum-stay",
                        "missing-unavailable",
                        "negative-unavailable",
                        "heterogeneous-unavailable",
                        "heterogeneous-filtered",
                        "conflict-unavailable",
                    })
                {
                    cases.Add(target.Alias, scenario, false);
                    cases.Add(target.Alias, scenario, true);
                }
            }

            return cases;
        }
    }

    /// <summary>Runs native temporal sources through both existing Core state strategies and owners.</summary>
    [Theory]
    [MemberData(nameof(ReductionComparisonCases))]
    public async Task Observe_NativeConservativeAndReducedJourneys_PreserveEachTimeOptimum(
        string target,
        string scenario,
        bool fastest
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, scenario),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await SeedAsync(database, scenario, cancellationToken);
        await using var host = database.CreateContext();
        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var reference = new GraphJourneyDiagnostics { Observations = new GraphExecutionObservations() };
        var candidate = new GraphJourneyDiagnostics { Observations = new GraphExecutionObservations() };
        var durations = scenario is "affine" or "nonfifo" or "missing-unavailable" or "conflict-unavailable"
            ? s_profile
            : s_direct;

        var waiting = scenario is "waiting" or "transfer" or "maximum-stay"
            ? JourneyWaiting.Allow(null, null)
            : JourneyWaiting.Forbidden;

        var baseline = BuildJourney(host, scenario, durations, waiting, GraphJourneyReduction.None, reference);
        var reduced = BuildJourney(host, scenario, durations, waiting, GraphJourneyReduction.All, candidate);
        GraphJourneyResult<long, int, int> first;
        GraphJourneyResult<long, int, int> second;
        int referenceCommands;
        int candidateCommands;

        // Act

        using (database.Probe.Observe())
        {
            first = fastest
                ? await baseline.FastestAsync(cancellationToken)
                : await baseline.EarliestArrivalAsync(cancellationToken);

            referenceCommands = database.Probe.Commands.Count;
        }

        using (database.Probe.Observe())
        {
            second = fastest
                ? await reduced.FastestAsync(cancellationToken)
                : await reduced.EarliestArrivalAsync(cancellationToken);

            candidateCommands = database.Probe.Commands.Count;
        }

        // Assert
        Assert.Equal(first.Outcome, second.Outcome);
        Assert.Equal(first.IsOptimal, second.IsOptimal);
        Assert.Equal(first.Journey?.Count, second.Journey?.Count);
        Assert.Equal(
            fastest
                ? first.Journey?.Duration.Ticks
                : first.Journey?.ArrivalUtc.Ticks,
            fastest
                ? second.Journey?.Duration.Ticks
                : second.Journey?.ArrivalUtc.Ticks);

        Assert.Equal(0, reference.Snapshot!.ObservedRetained);
        Assert.Equal(0, candidate.Snapshot!.ObservedRetained);
        Assert.True(reference.Snapshot.IsValid);
        Assert.True(candidate.Snapshot.IsValid);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.Empty(host.ChangeTracker.Entries());
        _output.WriteLine(
            JsonSerializer.Serialize(
                new
                {
                    Comparison = "V15",
                    Target = target,
                    Scenario = scenario,
                    Fastest = fastest,
                    Reference = new { State = Report(reference, referenceCommands) },
                    Candidate = new { State = Report(candidate, candidateCommands) },
                    Result = new
                    {
                        Outcome = first.Outcome.ToString(),
                        Hops = first.Journey?.Count,
                        DurationTicks = first.Journey?.Duration.Ticks,
                        ArrivalTicks = first.Journey?.ArrivalUtc.Ticks,
                    },
                }));
    }

    private static GraphJourneyQuery<long, int, int> BuildJourney(
        NativeContext host,
        string scenario,
        GraphDurations durations,
        JourneyWaiting waiting,
        GraphJourneyReduction rules,
        GraphJourneyDiagnostics diagnostics
    )
    {
        var graph = host
            .Graph<JourneyGraph>()
            .InGraph(7)
            .WithQueryOptions(
                new GraphQueryOptions
                {
                    MaxExaminedTransitions = 100000,
                    MaxRetainedSearchStates = 100000,
                    Algorithms = new GraphAlgorithmOptions
                    {
                        JourneyReductions = rules,
                        JourneyDiagnostics = diagnostics,
                    },
                });

        var query = graph
            .JourneysBetween(1, 3, durations, GraphEdgeAvailabilityRule.AtDeparture, waiting)
            .DepartAt(s_epoch)
            .ArrivalNoLaterThan(At(200));

        return scenario is "affine" or "nonfifo"
            ? query
                .DepartNoEarlierThan(s_epoch)
                .FirstDepartureNoLaterThan(At(20))
            : query;
    }

    private static object Report(
        GraphJourneyDiagnostics diagnostics,
        int commands
    ) => new
    {
        Commands = commands,
        diagnostics.Generated,
        diagnostics.Admitted,
        diagnostics.Discarded,
        diagnostics.Expanded,
        diagnostics.Dominated,
        diagnostics.Plateaus,
        diagnostics.TranslationUsed,
        diagnostics.SourceReads,
        diagnostics.TemporalOpens,
        diagnostics.Snapshot!.ObservedPeak,
        diagnostics.Snapshot.Acquired,
        diagnostics.Snapshot.Released,
        Arena = diagnostics.Snapshot.Capacity(GraphObservationStorage.ArenaSlots),
        Map = diagnostics.Snapshot.Capacity(GraphObservationStorage.StateKeyEntries),
        Ordered = diagnostics.Snapshot.Capacity(GraphObservationStorage.OrderedAgenda),
        Fair = diagnostics.Snapshot.Capacity(GraphObservationStorage.FairAgenda),
        Projections = diagnostics.Snapshot.Capacity(GraphObservationStorage.ProjectionSlots),
        Durations = diagnostics.Snapshot.Capacity(GraphObservationStorage.DurationRows),
        Availability = diagnostics.Snapshot.Capacity(GraphObservationStorage.AvailabilityRows),
        CollectorArrayCount = GraphExecutionObservations.FixedArrayCount,
        CollectorLongSlots = GraphExecutionObservations.FixedLongSlots,
    };
}
