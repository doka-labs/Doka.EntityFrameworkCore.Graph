namespace Doka.Graph.Tests;

public sealed partial class GraphJourneyComparisonTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    [Fact]
    public async Task ExploreAsync_CertifiedCycleClosure_IsAProofWhileABudgetStoppedReferenceRemainsUnknown()
    {
        // Arrange
        var first = CyclicSource();
        var second = CyclicSource();
        var third = CyclicSource();
        var firstIo = new GraphJourneyFootprintFixtures.Recorder();
        var secondIo = new GraphJourneyFootprintFixtures.Recorder();
        var thirdIo = new GraphJourneyFootprintFixtures.Recorder();
        var request = new GraphJourneyRequest(
            Utc(0),
            GraphJourneyStartMode.Exact,
            GraphJourneyWaitMode.Forbidden,
            GraphJourneyObjective.EarliestArrival);

        var referenceCounters = new GraphJourneyDiagnostics { Observations = new GraphExecutionObservations() };
        var reducedCounters = new GraphJourneyDiagnostics { Observations = new GraphExecutionObservations() };
        var unobservedCounters = new GraphJourneyDiagnostics();
        var input = CyclicClosureInput();

        var options = new GraphQueryOptions
        {
            MaxExaminedTransitions = 12,
            MaxRetainedSearchStates = 1024,
        };

        // Act
        var reference = await new GraphJourneyTraversal<string, string, int>(
            new GraphJourneyFootprintFixtures.RecordingSource(first, firstIo),
            reductions: GraphJourneyReduction.None,
            diagnostics: referenceCounters).ExploreAsync(
            "S",
            "T",
            request,
            options: options,
            direction: GraphTraversalDirection.Forward,
            cancellationToken: TestContext.Current.CancellationToken);

        var reduced = await new GraphJourneyTraversal<string, string, int>(
            new GraphJourneyFootprintFixtures.RecordingSource(second, secondIo),
            reductions: GraphJourneyReduction.R4,
            diagnostics: reducedCounters).ExecuteAsync(
            "S",
            "T",
            request,
            options: options,
            direction: GraphTraversalDirection.Forward,
            cancellationToken: TestContext.Current.CancellationToken);

        var plain = await new GraphJourneyTraversal<string, string, int>(
            new GraphJourneyFootprintFixtures.RecordingSource(third, thirdIo),
            reductions: GraphJourneyReduction.All,
            diagnostics: unobservedCounters).ExecuteAsync(
            "S",
            "T",
            request,
            options: options,
            direction: GraphTraversalDirection.Forward,
            cancellationToken: TestContext.Current.CancellationToken);

        var referenceReport = firstIo.Capture();
        var reducedReport = secondIo.Capture();
        var plainReport = thirdIo.Capture();
        Write(
            "observed-bounded-reference",
            4,
            first,
            referenceCounters,
            referenceReport,
            input,
            new
            {
                reference.IsComplete,
                stop = reference.StopReason.ToString(),
                result = reference.Result?.Outcome.ToString(),
                incumbent = GraphJourneyFootprintTests.WitnessData(reference.Incumbent),
            });

        Write(
            "observed-certified-R4",
            4,
            second,
            reducedCounters,
            reducedReport,
            input,
            new
            {
                outcome = reduced.Outcome.ToString(),
                reduced.IsOptimal,
            });

        Write(
            "unobserved-certified-All",
            4,
            third,
            unobservedCounters,
            plainReport,
            input,
            new
            {
                outcome = plain.Outcome.ToString(),
                plain.IsOptimal,
            });

        // Assert
        AssertObserved(first, referenceCounters, referenceReport, GraphJourneyFootprintFixtures.Mode.ObservedNone);
        AssertObserved(second, reducedCounters, reducedReport, GraphJourneyFootprintFixtures.Mode.ObservedAll);
        AssertObserved(third, unobservedCounters, plainReport, GraphJourneyFootprintFixtures.Mode.UnobservedAll);
        Assert.False(reference.IsComplete);
        Assert.Null(reference.Result);
        Assert.Null(reference.Incumbent);
        Assert.Equal(GraphStopReason.TransitionLimit, reference.StopReason);
        Assert.Equal(GraphJourneyOutcome.NoRoute, reduced.Outcome);
        Assert.True(reducedCounters.TranslationUsed);
        Assert.Equal(0, first.LastExecution!.RetainedRecords);
        Assert.Equal(0, second.LastExecution!.RetainedRecords);
        Assert.Equal(GraphJourneyOutcome.NoRoute, plain.Outcome);
        Assert.True(unobservedCounters.TranslationUsed);
        Assert.Null(unobservedCounters.Observations);
        Assert.Equal(0, third.LastExecution!.RetainedRecords);
        Assert.Equal(0, third.LiveJourneyCursors);
    }

    private static object CyclicClosureInput() => new
    {
        nodes = 3,
        edges = 2,
        constantDurationEdges = 2,
        unboundedNodeAndEdgeAvailability = true,
        selfLoop = true,
        firstDurationTicks = 0,
        loopDurationTicks = 1,
        proofContrast = "Bounded None stays unknown; certified reduced modes prove NoRoute. "
            + "These counts describe different proof completion, not equal completed proofs.",
    };
}
