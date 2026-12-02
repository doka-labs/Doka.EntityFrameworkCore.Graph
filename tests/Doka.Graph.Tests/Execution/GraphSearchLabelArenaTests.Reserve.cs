namespace Doka.Graph.Tests;

public sealed partial class GraphSearchLabelArenaTests
{
    [Fact]
    public void Reserve_DeniedReservation_PrecedesCompletePayloadConstruction()
    {
        // Arrange
        var execution = Scope(0);
        using var arena = new GraphSearchLabelArena<Payload>(execution);
        var constructed = false;

        // Act
        var error = Record.Exception(() =>
        {
            // WHY: Record.Exception completes this callback before arena is disposed.
            // ReSharper disable once AccessToDisposedClosure
            var reservation = arena.Reserve();
            constructed = true;

            // WHY: Record.Exception completes this callback before arena is disposed.
            // ReSharper disable once AccessToDisposedClosure
            arena.Commit(in reservation, new Payload("denied"));
        });

        // Assert
        Assert.IsType<GraphBudgetExceededException>(error);
        Assert.False(constructed);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Fact]
    public void Reserve_OverlappingReservation_IsRejectedBeforeAcquiringAnotherRecord()
    {
        // Arrange
        var execution = Scope(1);
        using var arena = new GraphSearchLabelArena<Payload>(execution);
        var reservation = arena.Reserve();

        // Act
        // WHY: Record.Exception completes this callback before arena is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var error = Record.Exception(() => arena.Reserve());
        var retained = execution.RetainedRecords;
        var index = arena.Commit(in reservation, new Payload("only"));
        var value = arena.Borrow(index)
            .Value;

        var cleanup = arena.CaptureRelease(index, null);

        // Assert
        Assert.IsType<InvalidOperationException>(error);
        Assert.Equal(1, retained);
        Assert.Equal("only", value);
        Assert.Null(cleanup);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Fact]
    public void Reserve_InvalidParent_CompensatesTheAcquiredReservationAndLeavesTheArenaUsable()
    {
        // Arrange
        var execution = Scope(1);
        using var arena = new GraphSearchLabelArena<Payload>(execution);

        // Act
        // WHY: Record.Exception completes this callback before arena is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var error = Record.Exception(() => arena.Reserve(0));
        var retained = execution.RetainedRecords;
        var index = Create(arena, "valid");
        arena.CaptureRelease(index, null);

        // Assert
        Assert.IsType<InvalidOperationException>(error);
        Assert.Equal(0, retained);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.False(arena.CleanupFailed);
    }

    [Fact]
    public void Reserve_ObservedPendingCompensationAndFree_ReuseRetainOnePayloadUnitPerActualOwner()
    {
        // Arrange
        var observations = new GraphExecutionObservations();
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 1 },
            observations: observations,
            timeProvider: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var arena = new GraphSearchLabelArena<Payload>(execution);
        var marker = new IOException("controlled pending payload");

        // Act
        var ticket = arena.Reserve();
        var pending = arena.Observe();
        var error = arena.Cancel(in ticket, marker);
        var index = Create(arena, "committed");
        var committed = arena.Observe();
        var before = observations.Capture();
        var cleanup = arena.CaptureRelease(index, null);
        var retired = arena.Observe();
        arena.Dispose();
        var final = observations.Capture();

        // Assert
        Assert.Equal(1, pending.PendingPayloads);
        Assert.Equal(0, pending.LivePayloads);
        Assert.Same(marker, error);
        Assert.Equal(0, committed.PendingPayloads);
        Assert.Equal(1, committed.LivePayloads);
        Assert.Equal(1, committed.LiveReferences);
        Assert.Equal(0, retired.LivePayloads);
        Assert.Equal(1, retired.FreeSlots);
        GraphExecutionObservationsTests.AssertLedger(before, 1, 1);
        GraphExecutionObservationsTests.AssertLedger(final, 0, 1);
        Assert.Equal(
            2,
            final.Role(GraphRetainedRole.LabelPayload)
                .Acquired);

        Assert.Equal(
            2,
            final.Role(GraphRetainedRole.LabelPayload)
                .Released);

        Assert.Equal(1, final.Work(GraphObservationMetric.LabelCommits));
        Assert.Equal(1, final.Work(GraphObservationMetric.LabelRetirements));
        Assert.Equal(1, final.Work(GraphObservationMetric.Compensations));
        Assert.Equal(
            0,
            final.Capacity(GraphObservationStorage.ArenaSlots)
                .Current);

        Assert.Equal(
            committed.Capacity,
            final.Capacity(GraphObservationStorage.ArenaSlots)
                .Peak);

        Assert.Null(cleanup);
        Assert.Equal(0, execution.RetainedRecords);
    }
}
