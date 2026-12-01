namespace Doka.Graph.Tests;

public sealed partial class GraphJourneyOwnershipTests
{
    [Fact]
    public void Create_PartialTimedOutputInterruption_RestoresLiveHistoryBeforeCleanup()
    {
        // Arrange
        GraphExecutionScope? observedExecution = null;
        long? observedBaseline = null;
        long? retainedAtInterruption = null;
        var armed = false;
        var expired = false;
        var sawPreReservationBaseline = false;
        var fillCheckpoints = 0;
        var clock = new ManualClock
        {
            Observe = () =>
            {
                if (expired)
                {
                    return 10;
                }

                // WHY: This deterministic probe intentionally observes live state changes during execution.
                // ReSharper disable once AccessToModifiedClosure
                if (!armed

                    // WHY: This deterministic probe intentionally observes live state changes during execution.
                    // ReSharper disable once AccessToModifiedClosure
                    || observedBaseline is not { } baseline

                    // WHY: This deterministic probe intentionally observes live state changes during execution.
                    // ReSharper disable once AccessToModifiedClosure
                    || observedExecution?.RetainedRecords is not { } retained)
                {
                    return 0;
                }

                sawPreReservationBaseline |= retained == baseline;

                if (retained == baseline + 3
                    && ++fillCheckpoints == 2)
                {
                    // WHY: Length counting and Retain's checkpoint still see baseline. The first
                    // reserved fill checkpoint returned0, so one actual step filled before this stop.
                    expired = true;
                    retainedAtInterruption = retained;

                    return 10;
                }

                return 0;
            },
        };

        var execution = new GraphExecutionScope(
            new GraphQueryOptions
            {
                MaxRetainedSearchStates = 11,
                MaxElapsedTime = TimeSpan.FromTicks(10),
            },
            clock,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        observedExecution = execution;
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
        observedBaseline = baseline;
        armed = true;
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
        Assert.True(sawPreReservationBaseline);
        Assert.True(expired);
        Assert.Equal(2, fillCheckpoints);
        Assert.Equal(8, baseline);
        Assert.Equal(11, retainedAtInterruption);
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
}
