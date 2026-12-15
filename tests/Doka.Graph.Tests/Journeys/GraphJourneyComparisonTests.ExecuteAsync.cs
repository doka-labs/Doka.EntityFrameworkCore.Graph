namespace Doka.Graph.Tests;

public sealed partial class GraphJourneyComparisonTests
{
    [Theory]
    [InlineData(0, (int)GraphJourneyReduction.R1)]
    [InlineData(1, (int)GraphJourneyReduction.R2)]
    [InlineData(2, (int)GraphJourneyReduction.R3)]
    [InlineData(3, (int)GraphJourneyReduction.R4)]
    [InlineData(0, (int)GraphJourneyReduction.All)]
    [InlineData(1, (int)GraphJourneyReduction.All)]
    [InlineData(2, (int)GraphJourneyReduction.All)]
    [InlineData(3, (int)GraphJourneyReduction.All)]

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    public async Task ExecuteAsync_ActualReferenceAndReducedOwners_MatchTheOracleWithoutAUniversalWinnerThreshold(
        int control,
        int reductionValue
    )
    {
        // Arrange
        var reduction = (GraphJourneyReduction)reductionValue;
        var graph = Fixture(control);
        var request = ComparisonRequest(control);
        var expected = GraphJourneyOracle.Solve(graph, "S", "T", request);
        var referenceIo = new GraphJourneyFootprintFixtures.Recorder();
        var reducedIo = new GraphJourneyFootprintFixtures.Recorder();
        var unobservedIo = new GraphJourneyFootprintFixtures.Recorder();
        var reference = Source(graph, control, referenceIo);
        var reduced = Source(graph, control, reducedIo);
        var unobserved = Source(graph, control, unobservedIo);
        var referenceCounters = new GraphJourneyDiagnostics { Observations = new GraphExecutionObservations() };
        var reducedCounters = new GraphJourneyDiagnostics { Observations = new GraphExecutionObservations() };
        var unobservedCounters = new GraphJourneyDiagnostics();
        var input = Input(graph, control);
        var options = new GraphQueryOptions
        {
            MaxExaminedTransitions = 1_000_000,
            MaxRetainedSearchStates = 100_000,
        };

        // Act
        var first = await new GraphJourneyTraversal<string, string, int>(
            new GraphJourneyFootprintFixtures.RecordingSource(reference, referenceIo),
            reductions: GraphJourneyReduction.None,
            diagnostics: referenceCounters).ExecuteAsync(
            "S",
            "T",
            request,
            options: options,
            direction: GraphTraversalDirection.Forward,
            cancellationToken: TestContext.Current.CancellationToken);

        var second = await new GraphJourneyTraversal<string, string, int>(
            new GraphJourneyFootprintFixtures.RecordingSource(reduced, reducedIo),
            reductions: reduction,
            diagnostics: reducedCounters).ExecuteAsync(
            "S",
            "T",
            request,
            options: options,
            direction: GraphTraversalDirection.Forward,
            cancellationToken: TestContext.Current.CancellationToken);

        var plain = await new GraphJourneyTraversal<string, string, int>(
            new GraphJourneyFootprintFixtures.RecordingSource(unobserved, unobservedIo),
            reductions: GraphJourneyReduction.All,
            diagnostics: unobservedCounters).ExecuteAsync(
            "S",
            "T",
            request,
            options: options,
            direction: GraphTraversalDirection.Forward,
            cancellationToken: TestContext.Current.CancellationToken);

        var referenceReport = referenceIo.Capture();
        var reducedReport = reducedIo.Capture();
        var plainReport = unobservedIo.Capture();
        Write(
            "observed-reference-None",
            control,
            reference,
            referenceCounters,
            referenceReport,
            input,
            OutcomeData(first));

        Write(
            "observed-" + reduction,
            control,
            reduced,
            reducedCounters,
            reducedReport,
            input,
            OutcomeData(second));

        Write(
            "unobserved-All",
            control,
            unobserved,
            unobservedCounters,
            plainReport,
            input,
            OutcomeData(plain));

        // Assert
        AssertObserved(reference, referenceCounters, referenceReport, GraphJourneyFootprintFixtures.Mode.ObservedNone);
        AssertObserved(reduced, reducedCounters, reducedReport, GraphJourneyFootprintFixtures.Mode.ObservedAll);
        AssertObserved(unobserved, unobservedCounters, plainReport, GraphJourneyFootprintFixtures.Mode.UnobservedAll);
        Assert.NotNull(expected);
        Assert.NotNull(first.Journey);
        Assert.NotNull(second.Journey);
        GraphJourneyWitnessOracle.AssertOptimal(graph, "S", "T", request, expected, first.Journey);
        GraphJourneyWitnessOracle.AssertOptimal(graph, "S", "T", request, expected, second.Journey);
        Assert.Equal(0, reference.LastExecution!.RetainedRecords);
        Assert.Equal(0, reduced.LastExecution!.RetainedRecords);
        Assert.Equal(0, reference.LiveJourneyCursors);
        Assert.Equal(0, reduced.LiveJourneyCursors);
        Assert.NotNull(plain.Journey);
        GraphJourneyWitnessOracle.AssertOptimal(graph, "S", "T", request, expected, plain.Journey);
        Assert.Equal(0, unobserved.LastExecution!.RetainedRecords);
        Assert.Equal(0, unobserved.LiveJourneyCursors);
        if (request.Objective is GraphJourneyObjective.Fastest)
        {
            Assert.Equal(second.Journey.Duration, plain.Journey.Duration);
        }
        else
        {
            Assert.Equal(second.Journey.ArrivalUtc, plain.Journey.ArrivalUtc);
        }

        Assert.Equal(second.Journey.Count, plain.Journey.Count);
        Assert.Null(unobservedCounters.Observations);
    }

    private static GraphJourneyRequest ComparisonRequest(
        int control
    ) => new(
        Utc(0),
        GraphJourneyStartMode.AtOrAfter,
        control == 3
            ? GraphJourneyWaitMode.Forbidden
            : GraphJourneyWaitMode.Allowed,
        control is 0 or 3
            ? GraphJourneyObjective.Fastest
            : GraphJourneyObjective.EarliestArrival,
        maximumTotalWait: control == 0
            ? TimeSpan.FromTicks(4)
            : null,
        latestFirstDeparture: Utc(5));

    private static object OutcomeData(
        GraphJourneyResult<string, string, int> result
    ) => new
    {
        outcome = result.Outcome.ToString(),
        result.IsOptimal,
        witness = GraphJourneyFootprintTests.WitnessData(result.Journey),
    };
}
