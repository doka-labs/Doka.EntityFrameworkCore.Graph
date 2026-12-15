namespace Doka.Graph.Tests;

public sealed partial class GraphJourneyOwnershipTests
{
    [Fact]
    public void Create_PartialTimedOutputInterruption_RestoresLiveHistoryBeforeCleanup()
    {
        // Arrange
        var probe = new InterruptionProbe();
        var clock = new ManualClock { Observe = probe.Observe };
        var execution = new GraphExecutionScope(
            new GraphQueryOptions
            {
                MaxRetainedSearchStates = 11,
                MaxElapsedTime = TimeSpan.FromTicks(10),
            },
            clock,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        probe.Execution = execution;
        using var state = new GraphJourneyStateStore<string, int>(
            execution,
            StringComparer.Ordinal,
            Request(),
            GraphJourneyReduction.None,
            false,
            new GraphJourneyDiagnostics());

        GraphJourney<string, string, int>? unpublished = null;

        // Act
        var history = RetainedReconstructionHistory(state);
        var baseline = execution.RetainedRecords;
        probe.Baseline = baseline;
        probe.Armed = true;
        var error = Record.Exception(() => unpublished = GraphJourneyReconstruction.Create(
            new GraphReference<string>("fixture"),

            // WHY: Record.Exception completes this callback before state is disposed.
            // ReSharper disable once AccessToDisposedClosure
            state,
            history.Child,
            Utc(0),
            execution));

        var restored = execution.RetainedRecords;
        var oldOriginal = state.Borrow(state.Parent(history.Child))
            .Edge;

        var peak = execution.PeakRetainedRecords;
        var cleanup = state.CaptureRelease(history.Replacement, null);
        cleanup = state.CaptureRelease(history.Child, cleanup);
        cleanup = state.CaptureRelease(history.Initial, cleanup);
        cleanup = GraphReadCleanup.Capture(state, cleanup);

        if (unpublished is { } unexpected)
        {
            unexpected.Discard();
            cleanup = GraphReadCleanup.Release(execution, unexpected.Count, cleanup);
        }

        var final = execution.RetainedRecords;

        // Assert
        var budget = Assert.IsType<GraphBudgetExceededException>(error);
        Assert.Equal(GraphBudgetKind.ElapsedTime, budget.Budget);
        Assert.True(execution.IsOwnedBudgetFailure(budget));
        Assert.False(budget.HasCleanupOrigin);
        Assert.True(probe.SawPreReservationBaseline);
        Assert.True(probe.Expired);
        Assert.Equal(2, probe.FillCheckpoints);
        Assert.Equal(8, baseline);
        Assert.Equal(11, probe.RetainedAtInterruption);
        Assert.Equal(11, peak);
        Assert.Null(unpublished);
        Assert.Equal(baseline, restored);
        Assert.Equal(11, oldOriginal);
        Assert.Null(cleanup);
        Assert.False(state.CleanupFailed);
        Assert.Equal(0, final);
    }

    [Fact]
    public void Create_TimedOutputReservationDenial_PreservesHistoryBelowRequiredOverlap()
    {
        // Arrange
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 10 },
            TestContext.Current.CancellationToken);

        using var state = new GraphJourneyStateStore<string, int>(
            execution,
            StringComparer.Ordinal,
            Request(),
            GraphJourneyReduction.None,
            false,
            new GraphJourneyDiagnostics());

        GraphJourney<string, string, int>? unpublished = null;

        // Act
        var history = RetainedReconstructionHistory(state);
        var baseline = execution.RetainedRecords;
        var error = Record.Exception(() => unpublished = GraphJourneyReconstruction.Create(
            new GraphReference<string>("fixture"),

            // WHY: Record.Exception completes this callback before state is disposed.
            // ReSharper disable once AccessToDisposedClosure
            state,
            history.Child,
            Utc(0),
            execution));

        var unchanged = execution.RetainedRecords;
        var peak = execution.PeakRetainedRecords;
        var oldOriginal = state.Borrow(state.Parent(history.Child))
            .Edge;

        var cleanup = state.CaptureRelease(history.Replacement, null);
        cleanup = state.CaptureRelease(history.Child, cleanup);
        cleanup = state.CaptureRelease(history.Initial, cleanup);
        cleanup = GraphReadCleanup.Capture(state, cleanup);

        if (unpublished is { } unexpected)
        {
            unexpected.Discard();
            cleanup = GraphReadCleanup.Release(execution, unexpected.Count, cleanup);
        }

        var final = execution.RetainedRecords;

        // Assert
        var budget = Assert.IsType<GraphBudgetExceededException>(error);
        Assert.Equal(GraphBudgetKind.RetainedSearchStates, budget.Budget);
        Assert.True(execution.IsOwnedBudgetFailure(budget));
        Assert.False(budget.HasCleanupOrigin);
        Assert.Equal(8, baseline);
        Assert.Equal(baseline, unchanged);
        Assert.Equal(8, peak);
        Assert.Null(unpublished);
        Assert.Equal(11, oldOriginal);
        Assert.Null(cleanup);
        Assert.False(state.CleanupFailed);
        Assert.Equal(0, final);
    }

    /// <summary>Stops elapsed-time checks after the second reserved timed-output fill checkpoint.</summary>
    private sealed class InterruptionProbe
    {
        internal GraphExecutionScope? Execution { get; set; }

        internal long? Baseline { get; set; }

        internal bool Armed { get; set; }

        internal bool Expired { get; private set; }

        internal bool SawPreReservationBaseline { get; private set; }

        internal int FillCheckpoints { get; private set; }

        internal long? RetainedAtInterruption { get; private set; }

        internal long Observe()
        {
            if (Expired)
            {
                return 10;
            }

            if (!Armed
                || Baseline is not { } baseline
                || Execution?.RetainedRecords is not { } retained)
            {
                return 0;
            }

            SawPreReservationBaseline |= retained == baseline;

            if (retained == baseline + 3
                && ++FillCheckpoints == 2)
            {
                // WHY: Length counting and Retain's checkpoint still see baseline. The first
                // reserved fill checkpoint returned0, so one actual step filled before this stop.
                Expired = true;
                RetainedAtInterruption = retained;

                return 10;
            }

            return 0;
        }
    }
}
