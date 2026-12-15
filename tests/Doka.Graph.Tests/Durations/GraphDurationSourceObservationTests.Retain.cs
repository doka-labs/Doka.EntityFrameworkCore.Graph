namespace Doka.Graph.Tests;

public sealed partial class GraphDurationSourceObservationTests
{
    [Theory]
    [InlineData(null)]
    [InlineData(4L)]
    public async Task Retain_SelectedUtcPrefix_RemainsVisibleAfterInternalRowsRetire(
        long? limit
    )
    {
        // Arrange
        var observations = new GraphExecutionObservations();
        var execution = Scope(observations, limit, TestContext.Current.CancellationToken);
        var source = MinimalUtcSource();

        // WHY: Arrange declares the results that Act assigns, partly inside try blocks or closures, and Assert reads.
        // ReSharper disable once JoinDeclarationAndInitializer
        IGraphDurationContributionCursor? cursor;

        // WHY: Arrange declares row so the sections stay separate; Act assigns it and Assert reads it.
        // ReSharper disable once JoinDeclarationAndInitializer
        GraphDurationContribution row;

        // WHY: Arrange declares held so the sections stay separate; Act assigns it and Assert reads it.
        // ReSharper disable once JoinDeclarationAndInitializer
        GraphExecutionObservations.Snapshot? held;

        // Act
        execution.Retain(1, GraphRetainedRole.SourceCursor);
        cursor = await source.OpenAsync(
            new GraphTickRange(2000, 2001),
            execution,
            TestContext.Current.CancellationToken);

        var batch = await cursor.ReadAsync(1, TestContext.Current.CancellationToken);
        var count = batch!.Count;
        row = batch[0];
        held = observations.Capture();
        batch.Dispose();
        var eof = await cursor.ReadAsync(1, TestContext.Current.CancellationToken);
        await cursor.DisposeAsync();
        execution.Release(1, GraphRetainedRole.SourceCursor);
        var final = observations.Capture();

        // Assert
        AssertClosed(final, execution);
        Assert.Equal(1, count);
        Assert.Equal(new GraphJourneyTemporalRange(2000, 2001), row.Domain);
        Assert.Equal(new BigInteger(2000), row.OriginShift);
        Assert.Equal(new GraphDurationFunction(1, 0, 1), row.Function);
        Assert.Null(eof);
        Assert.True(cursor.Coverage.IsComplete);
        Assert.Equal(2001, cursor.Coverage.ProvenUntilExclusive);
        GraphExecutionObservationsTests.AssertLedger(held, 3, 4);
        Assert.Equal(4, held.ObservedPeak);
        Assert.Equal(
            1,
            held.Role(GraphRetainedRole.SourceCursor)
                .AtGlobalPeak);

        Assert.Equal(
            1,
            held.Role(GraphRetainedRole.DurationWorkingRow)
                .AtGlobalPeak);

        Assert.Equal(
            1,
            held.Role(GraphRetainedRole.ProjectionBatch)
                .AtGlobalPeak);

        Assert.Equal(
            1,
            held.Role(GraphRetainedRole.ProjectionRow)
                .AtGlobalPeak);

        Assert.Equal(
            0,
            held.Role(GraphRetainedRole.DurationWorkingRow)
                .Current);

        Assert.Equal(1, final.Work(GraphObservationMetric.UtcPositionsSelected));
        Assert.Equal(1000, final.Work(GraphObservationMetric.UtcPositionsSkipped));
        Assert.Equal(2, final.Work(GraphObservationMetric.DurationRowsCopied));
        Assert.Equal(1, final.Work(GraphObservationMetric.ProjectionRowsCopied));
        Assert.Equal(0, execution.ExaminedTransitions);
        Assert.Equal(
            limit is null
                ? null
                : 0L,
            execution.RetainedRecords);

        Assert.Equal(
            limit is null
                ? null
                : 4L,
            execution.PeakRetainedRecords);
    }

    [Fact]
    public async Task Retain_DeniedUtcOutputReservation_LeavesNoUnhandedOwner()
    {
        // Arrange
        var observations = new GraphExecutionObservations();
        var execution = Scope(observations, 3, TestContext.Current.CancellationToken);
        var source = MinimalUtcSource();

        // Act
        execution.Retain(1, GraphRetainedRole.SourceCursor);
        var cursor = await source.OpenAsync(
            new GraphTickRange(2000, 2001),
            execution,
            TestContext.Current.CancellationToken);

        GraphDurationContributionBatch? output = null;
        var error = await Record.ExceptionAsync(async ()
            => output = await cursor.ReadAsync(1, TestContext.Current.CancellationToken));

        await cursor.DisposeAsync();
        execution.Release(1, GraphRetainedRole.SourceCursor);
        var final = observations.Capture();

        // Assert
        AssertClosed(final, execution);
        var failure = Assert.IsType<GraphBudgetExceededException>(error);
        Assert.True(execution.IsEligibleBudgetStop(failure));
        Assert.Equal(GraphBudgetKind.RetainedSearchStates, failure.Budget);
        Assert.Null(output);
        Assert.False(cursor.Coverage.IsComplete);
        Assert.Equal(2000, cursor.Coverage.ProvenUntilExclusive);
        Assert.Equal(3, final.ObservedPeak);
        Assert.Equal(
            0,
            final.Role(GraphRetainedRole.ProjectionRow)
                .Acquired);

        Assert.Equal(0, final.Work(GraphObservationMetric.ProjectionRowsCommitted));
    }

    [Fact]
    public async Task Retain_DeniedSecondAbsoluteAppend_RestoresCoverageAndOutputOwnership()
    {
        // Arrange
        var profile = GraphDurationProfile.Create([Constant(0, 1, 1), Constant(2, 3, 2)]);
        var observations = new GraphExecutionObservations();
        var execution = Scope(observations, 3, TestContext.Current.CancellationToken);

        // Act
        execution.Retain(1, GraphRetainedRole.SourceCursor);
        var cursor = await new GraphDurationProfileSource(profile).OpenAsync(
            new GraphTickRange(0, 3),
            execution,
            TestContext.Current.CancellationToken);

        var before = cursor.Coverage;
        GraphDurationContributionBatch? output = null;
        var error = await Record.ExceptionAsync(async ()
            => output = await cursor.ReadAsync(2, TestContext.Current.CancellationToken));

        await cursor.DisposeAsync();
        execution.Release(1, GraphRetainedRole.SourceCursor);
        var final = observations.Capture();

        // Assert
        AssertClosed(final, execution);
        var failure = Assert.IsType<GraphBudgetExceededException>(error);
        Assert.True(execution.IsEligibleBudgetStop(failure));
        Assert.Equal(before, cursor.Coverage);
        Assert.Null(output);
        Assert.Equal(
            1,
            final.Role(GraphRetainedRole.ProjectionRow)
                .Acquired);

        Assert.Equal(
            1,
            final.Role(GraphRetainedRole.ProjectionRow)
                .Released);

        Assert.Equal(1, final.Work(GraphObservationMetric.ProjectionRowsCommitted));
        Assert.Equal(1, final.Work(GraphObservationMetric.ProjectionRowsCleared));
        Assert.Equal(3, final.ObservedPeak);
    }

    [Fact]
    public async Task Retain_FaultAfterCopiedCuts_PreservesIndependentCleanupObjects()
    {
        // Arrange
        var primary = new ArgumentException("cut EOF failure");
        var cleanup = new InvalidOperationException("cut disposal failure");
        var cuts = new ContributionCutProbe([new GraphJourneyTemporalRange(2, 3), new GraphJourneyTemporalRange(6, 7)])
        {
            BeforeEof = () => throw primary,
            DisposeFailure = cleanup,
        };

        var observations = new GraphExecutionObservations();
        var execution = Scope(observations, 64, TestContext.Current.CancellationToken);
        var source = CutSource(cuts);

        // Act
        execution.Retain(1, GraphRetainedRole.SourceCursor);
        var cursor = await source.OpenAsync(
            new GraphTickRange(0, 10),
            execution,
            TestContext.Current.CancellationToken);

        var error = await Record.ExceptionAsync(async () => await cursor.ReadAsync(
            1,
            TestContext.Current.CancellationToken));

        await cursor.DisposeAsync();
        execution.Release(1, GraphRetainedRole.SourceCursor);
        var final = observations.Capture();

        // Assert
        AssertClosed(final, execution);
        var failures = Assert
            .IsType<AggregateException>(error)
            .Flatten()
            .InnerExceptions;

        Assert.Contains(primary, failures);
        Assert.Contains(cleanup, failures);
        Assert.False(cursor.Coverage.IsComplete);
        Assert.Equal(2, final.Work(GraphObservationMetric.CutsCopied));
        Assert.Equal(1, final.Work(GraphObservationMetric.AvailabilitySourceOpens));
        Assert.Equal(3, final.Work(GraphObservationMetric.AvailabilitySourceReads));
        Assert.Equal(0, final.Work(GraphObservationMetric.AvailabilitySourceEofs));
        Assert.Equal(2, final.Work(GraphObservationMetric.AvailabilityRowsReturned));
        Assert.Equal(1, cuts.DisposeCalls);
    }

    [Fact]
    public async Task Retain_SuspendedTrueCutCancellation_UsesOriginalOperationToken()
    {
        // Arrange
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cuts = new ContributionCutProbe([]) { ReadGate = gate };
        var observations = new GraphExecutionObservations();
        var execution = Scope(observations, 64, cancellation.Token);

        // Act
        execution.Retain(1, GraphRetainedRole.SourceCursor);
        var cursor = await CutSource(cuts)
            .OpenAsync(new GraphTickRange(0, 10), execution, TestContext.Current.CancellationToken);

        var pending = cursor
            .ReadAsync(1, cancellation.Token)
            .AsTask();

        var suspended = cuts.ReadStarted && !pending.IsCompleted;

        // WHY: Keep the controlled cancellation point synchronous before observing or releasing the paused read and
        // its ownership state.
        // ReSharper disable once MethodHasAsyncOverload
        cancellation.Cancel();
        var error = await Record.ExceptionAsync(async () => await pending);
        gate.TrySetResult();
        await cursor.DisposeAsync();
        execution.Release(1, GraphRetainedRole.SourceCursor);
        var final = observations.Capture();

        // Assert
        AssertClosed(final, execution);
        Assert.True(suspended);
        Assert.Equal(
            cancellation.Token,
            Assert.IsType<OperationCanceledException>(error, exactMatch: false)
                .CancellationToken);

        Assert.False(cursor.Coverage.IsComplete);
        Assert.Equal(1, cuts.DisposeCalls);
        Assert.Equal(1, final.Work(GraphObservationMetric.AvailabilitySourceReads));
        Assert.Equal(0, final.Work(GraphObservationMetric.AvailabilitySourceEofs));
        Assert.Equal(0, final.Work(GraphObservationMetric.CutsCopied));
    }
}
