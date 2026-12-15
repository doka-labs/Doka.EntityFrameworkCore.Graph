namespace Doka.Graph.Tests;

public sealed partial class GraphRecurrenceObservationTests
{
    [Fact]
    public async Task Retain_DeniedCopiedCut_DoesNotConsumeItsInputOwners()
    {
        // Arrange
        var cuts = new ContributionCutProbe([new GraphJourneyTemporalRange(2, 3)]);
        var source = new GraphRecurrenceAvailabilitySource(GraphDurationContributionTests.Rule(0, 8, 10, 1), cuts);
        var observations = new GraphExecutionObservations();
        var execution = Scope(observations, 6);

        // Act
        execution.Retain(1, GraphRetainedRole.SourceCursor);
        var cursor = await source.OpenAsync(new GraphTickRange(0, 8), execution, TestContext.Current.CancellationToken);
        GraphJourneyWindowBatch? output = null;
        var error = await Record.ExceptionAsync(async ()
            => output = await cursor.ReadAsync(1, TestContext.Current.CancellationToken));

        await cursor.DisposeAsync();
        execution.Release(1, GraphRetainedRole.SourceCursor);
        var final = observations.Capture();

        // Assert
        GraphDurationSourceObservationTests.AssertClosed(final, execution);
        var failure = Assert.IsType<GraphBudgetExceededException>(error);
        Assert.True(execution.IsEligibleBudgetStop(failure));
        Assert.Null(output);
        Assert.False(cursor.Coverage.IsComplete);
        Assert.Equal(6, final.ObservedPeak);
        Assert.Equal(
            0,
            final.Role(GraphRetainedRole.CutRow)
                .Acquired);

        Assert.Equal(0, final.Work(GraphObservationMetric.CutsCopied));
        Assert.Equal(
            1,
            final.Role(GraphRetainedRole.ProjectionRow)
                .Acquired);

        Assert.Equal(
            1,
            final.Role(GraphRetainedRole.ProjectionRow)
                .Released);

        Assert.Equal(1, cuts.DisposeCalls);
    }

    [Fact]
    public async Task Retain_IncompleteTrueCutEof_RemainsAContractError()
    {
        // Arrange
        var cleanup = new IOException("independent cut cleanup");
        var cuts = new ContributionCutProbe([new GraphJourneyTemporalRange(2, 3)])
        {
            Complete = false,
            DisposeFailure = cleanup,
        };

        var source = new GraphRecurrenceAvailabilitySource(GraphDurationContributionTests.Rule(0, 8, 10, 1), cuts);
        var observations = new GraphExecutionObservations();
        var execution = Scope(observations);

        // Act
        execution.Retain(1, GraphRetainedRole.SourceCursor);
        var cursor = await source.OpenAsync(new GraphTickRange(0, 8), execution, TestContext.Current.CancellationToken);
        var error = await Record.ExceptionAsync(async () => await cursor.ReadAsync(
            1,
            TestContext.Current.CancellationToken));

        await cursor.DisposeAsync();
        execution.Release(1, GraphRetainedRole.SourceCursor);
        var final = observations.Capture();

        // Assert
        GraphDurationSourceObservationTests.AssertClosed(final, execution);
        var failures = Assert
            .IsType<AggregateException>(error)
            .Flatten()
            .InnerExceptions;

        Assert.Contains(cleanup, failures);
        Assert.Contains(failures, failure => failure is InvalidOperationException);
        Assert.False(cursor.Coverage.IsComplete);
        Assert.Equal(0, cursor.Coverage.ProvenUntilExclusive);
        Assert.Equal(1, final.Work(GraphObservationMetric.CutsCopied));
        Assert.Equal(1, final.Work(GraphObservationMetric.AvailabilitySourceEofs));
        Assert.Equal(1, cuts.DisposeCalls);
    }

    [Fact]
    public async Task Retain_CancellationAfterARealGapCell_UnwindsEveryTransientOwner()
    {
        // Arrange
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var observations = new GraphExecutionObservations();
        var clock = new GapCancellationClock(observations, cancellation);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions
            {
                MaxRetainedSearchStates = 128,
                MaxElapsedTime = TimeSpan.FromDays(1),
            },
            clock,
            observations,
            cancellation.Token);

        var day = CalendarTestFixtures.Utc(2026, 3, 29);
        var source = new GraphRecurrenceAvailabilitySource(ClockRule(day, GraphClockGap.ShiftForward));

        // Act
        execution.Retain(1, GraphRetainedRole.SourceCursor);
        var cursor = await source.OpenAsync(
            new GraphTickRange(
                day.Ticks,
                day.AddDays(1)
                    .Ticks),
            execution,
            TestContext.Current.CancellationToken);

        var error = await Record.ExceptionAsync(async () => await cursor.ReadAsync(
            1,
            TestContext.Current.CancellationToken));

        await cursor.DisposeAsync();
        execution.Release(1, GraphRetainedRole.SourceCursor);
        var final = observations.Capture();

        // Assert
        GraphDurationSourceObservationTests.AssertClosed(final, execution);
        Assert.True(clock.SawZoneCell);
        Assert.Equal(
            cancellation.Token,
            Assert.IsType<OperationCanceledException>(error, exactMatch: false)
                .CancellationToken);

        Assert.False(cursor.Coverage.IsComplete);
        Assert.True(
            final.Role(GraphRetainedRole.ZoneCell)
                .Acquired
            > 0);

        Assert.True(
            final.Role(GraphRetainedRole.ZoneCut)
                .Acquired
            > 0);

        Assert.True(
            final.Capacity(GraphObservationStorage.ZoneCells)
                .Peak
            > 0);
    }

    [Fact]
    public async Task Retain_RepeatedSourceDisposal_DoesNotWithdrawCapacityTwice()
    {
        // Arrange
        var day = CalendarTestFixtures.Utc(2026, 10, 25);
        var source = new GraphRecurrenceAvailabilitySource(ClockRule(day, GraphClockGap.Error, GraphClockFold.Both));
        var observations = new GraphExecutionObservations();
        var execution = Scope(observations);

        // Act
        execution.Retain(1, GraphRetainedRole.SourceCursor);
        var cursor = await source.OpenAsync(
            new GraphTickRange(
                day.Ticks,
                day.AddDays(1)
                    .Ticks),
            execution,
            TestContext.Current.CancellationToken);

        var batch = await cursor.ReadAsync(1, TestContext.Current.CancellationToken);
        var count = batch!.Count;
        var pending = observations.Capture();
        await cursor.DisposeAsync();
        var once = observations.Capture();
        await cursor.DisposeAsync();
        var twice = observations.Capture();
        var row = batch[0];
        batch.Dispose();
        execution.Release(1, GraphRetainedRole.SourceCursor);
        var final = observations.Capture();

        // Assert
        GraphDurationSourceObservationTests.AssertClosed(final, execution);
        Assert.Equal(1, count);
        Assert.Equal(
            new GraphJourneyTemporalRange(
                CalendarTestFixtures.Utc(2026, 10, 25, 0, 15)
                    .Ticks,
                CalendarTestFixtures.Utc(2026, 10, 25, 0, 25)
                    .Ticks),
            row);

        Assert.Equal(
            1,
            pending.Role(GraphRetainedRole.AvailabilityWorkingRow)
                .Current);

        Assert.True(
            pending.Capacity(GraphObservationStorage.CalendarPending)
                .Current
            >= 2);

        Assert.Equal(3, once.ObservedRetained);
        Assert.Equal(once.ObservedRetained, twice.ObservedRetained);
        Assert.Equal(once.Acquired, twice.Acquired);
        Assert.Equal(once.Released, twice.Released);
        Assert.Equal(
            once.Capacity(GraphObservationStorage.CalendarPending),
            twice.Capacity(GraphObservationStorage.CalendarPending));

        Assert.Equal(
            0,
            twice.Capacity(GraphObservationStorage.CalendarPending)
                .Current);

        Assert.Equal(
            once.Work(GraphObservationMetric.CursorCleanups),
            twice.Work(GraphObservationMetric.CursorCleanups));
    }
}
