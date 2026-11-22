namespace Doka.Graph.Tests;

public sealed class GraphRecurrenceObservationTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DrainAsync_Connected_UnionDoesNotPretendToEnumerateOriginalUtcPositions(
        bool connected
    )
    {
        // Arrange
        var rule = GraphDurationContributionTests.Rule(
            0,
            connected
                ? 4
                : 1,
            2,
            3);

        var source = new GraphRecurrenceAvailabilitySource(rule);
        var observations = new GraphExecutionObservations();
        var execution = Scope(observations);

        // Act
        var result = await DrainAsync(
            source,
            new GraphTickRange(0, 8),
            execution,
            cancellationToken: TestContext.Current.CancellationToken);

        var final = observations.Capture();

        // Assert
        GraphDurationSourceObservationTests.AssertClosed(final, execution);
        Assert.Equal(
            connected
                ? [new GraphJourneyTemporalRange(0, 8)]
                :
                [
                    new GraphJourneyTemporalRange(0, 1), new GraphJourneyTemporalRange(2, 3),
                    new GraphJourneyTemporalRange(4, 5),
                ],
            result.Rows);

        Assert.True(result.Coverage.IsComplete);
        Assert.Equal(8, result.Coverage.ProvenUntilExclusive);
        Assert.Equal(
            connected
                ? 0
                : 3,
            final.Work(GraphObservationMetric.UtcPositionsSelected));

        Assert.Equal(
            connected
                ? 1
                : 3,
            final.Work(GraphObservationMetric.AvailabilityWindowsScanned));

        Assert.Equal(
            connected
                ? 1
                : 3,
            final.Work(GraphObservationMetric.ProjectionRowsCopied));

        Assert.Equal(0, execution.ExaminedTransitions);
    }

    [Fact]
    public async Task DrainAsync_TrueCutNormalization_ExposesIndependentCopyAndScratchOwners()
    {
        // Arrange
        var cuts = new ContributionCutProbe(
        [
            new GraphJourneyTemporalRange(3, 5), new GraphJourneyTemporalRange(2, 3),
            new GraphJourneyTemporalRange(2, 4),
        ]);

        var source = new GraphRecurrenceAvailabilitySource(GraphDurationContributionTests.Rule(0, 8, 10, 1), cuts);
        var observations = new GraphExecutionObservations();
        var execution = Scope(observations);

        // Act
        var result = await DrainAsync(
            source,
            new GraphTickRange(0, 8),
            execution,
            cancellationToken: TestContext.Current.CancellationToken);

        var final = observations.Capture();

        // Assert
        GraphDurationSourceObservationTests.AssertClosed(final, execution);
        Assert.Equal(new GraphJourneyTemporalRange[] { new(0, 2), new(5, 8) }, result.Rows);
        Assert.True(result.Coverage.IsComplete);
        Assert.Equal(3, final.Work(GraphObservationMetric.CutsCopied));
        Assert.Equal(3, final.Work(GraphObservationMetric.CutsSorted));
        Assert.Equal(2, final.Work(GraphObservationMetric.CutsMerged));
        Assert.Equal(
            3,
            final.Role(GraphRetainedRole.CutRow)
                .Peak);

        Assert.Equal(
            1,
            final.Role(GraphRetainedRole.Scratch)
                .Acquired);

        Assert.Equal(
            1,
            final.Role(GraphRetainedRole.Scratch)
                .Released);

        Assert.Equal(1, final.Work(GraphObservationMetric.AvailabilitySourceOpens));
        Assert.Equal(4, final.Work(GraphObservationMetric.AvailabilitySourceReads));
        Assert.Equal(1, final.Work(GraphObservationMetric.AvailabilitySourceEofs));
        Assert.Equal(3, final.Work(GraphObservationMetric.AvailabilityRowsReturned));
        Assert.Equal(5, final.Work(GraphObservationMetric.ProjectionRowsCopied));
        Assert.True(final.ObservedPeak >= 9);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DrainAsync_ActualClockGapPolicy_ReleasesItsPartitionBeforeReturning(
        bool skip
    )
    {
        // Arrange
        var day = CalendarTestFixtures.Utc(2026, 3, 29);
        var rule = ClockRule(
            day,
            skip
                ? GraphClockGap.SkipOccurrence
                : GraphClockGap.ShiftForward);

        var source = new GraphRecurrenceAvailabilitySource(rule);
        var observations = new GraphExecutionObservations();
        var execution = Scope(observations);

        // Act
        var result = await DrainAsync(
            source,
            new GraphTickRange(
                day.Ticks,
                day.AddDays(1)
                    .Ticks),
            execution,
            cancellationToken: TestContext.Current.CancellationToken);

        var final = observations.Capture();

        // Assert
        GraphDurationSourceObservationTests.AssertClosed(final, execution);
        Assert.True(result.Coverage.IsComplete);
        Assert.True(
            final.Role(GraphRetainedRole.ZoneCut)
                .Acquired
            > 0);

        Assert.True(
            final.Role(GraphRetainedRole.ZoneCell)
                .Acquired
            > 0);

        Assert.True(
            final.Capacity(GraphObservationStorage.ZoneCuts)
                .Peak
            > 0);

        Assert.True(
            final.Capacity(GraphObservationStorage.ZoneCells)
                .Peak
            > 0);

        Assert.True(final.Work(GraphObservationMetric.ZoneCellsCreated) > 0);
        Assert.Equal(
            skip
                ? 1
                : 2,
            final.Work(GraphObservationMetric.ClockInversions));

        Assert.Equal(
            skip
                ? 0
                : 1,
            final.Work(GraphObservationMetric.ClockPartnersComposed));

        if (skip)
        {
            Assert.Empty(result.Rows);
            Assert.Equal(
                0,
                final.Role(GraphRetainedRole.ClockCandidate)
                    .Acquired);

            Assert.Equal(0, final.Work(GraphObservationMetric.CalendarOccurrencesAccepted));
        }
        else
        {
            Assert.Equal(
                new GraphJourneyTemporalRange(
                    CalendarTestFixtures.Utc(2026, 3, 29, 1, 15)
                        .Ticks,
                    CalendarTestFixtures.Utc(2026, 3, 29, 1, 25)
                        .Ticks),
                Assert.Single(result.Rows));

            Assert.True(
                final.Role(GraphRetainedRole.ClockCandidate)
                    .Acquired
                > 0);

            Assert.Equal(1, final.Work(GraphObservationMetric.CalendarOccurrencesAccepted));
        }
    }

    [Fact]
    public async Task DrainAsync_FoldPartners_ShareOneAcceptedLogicalOccurrence()
    {
        // Arrange
        var day = CalendarTestFixtures.Utc(2026, 10, 25);
        var source = new GraphRecurrenceAvailabilitySource(ClockRule(day, GraphClockGap.Error, GraphClockFold.Both));
        var observations = new GraphExecutionObservations();
        var execution = Scope(observations);

        // Act
        var result = await DrainAsync(
            source,
            new GraphTickRange(
                day.Ticks,
                day.AddDays(1)
                    .Ticks),
            execution,
            cancellationToken: TestContext.Current.CancellationToken);

        var final = observations.Capture();

        // Assert
        GraphDurationSourceObservationTests.AssertClosed(final, execution);
        Assert.Equal(
            new GraphJourneyTemporalRange[]
            {
                new(
                    CalendarTestFixtures.Utc(2026, 10, 25, 0, 15)
                        .Ticks,
                    CalendarTestFixtures.Utc(2026, 10, 25, 0, 25)
                        .Ticks),
                new(
                    CalendarTestFixtures.Utc(2026, 10, 25, 1, 15)
                        .Ticks,
                    CalendarTestFixtures.Utc(2026, 10, 25, 1, 25)
                        .Ticks),
            },
            result.Rows);

        Assert.True(result.Coverage.IsComplete);
        Assert.Equal(1, final.Work(GraphObservationMetric.CalendarPositionsExamined));
        Assert.Equal(1, final.Work(GraphObservationMetric.CalendarOccurrencesAccepted));
        Assert.Equal(2, final.Work(GraphObservationMetric.ClockPartnersComposed));
        Assert.Equal(2, final.Work(GraphObservationMetric.ClockCandidatesComposed));
        Assert.Equal(
            4,
            final.Role(GraphRetainedRole.CalendarOccurrence)
                .Peak);

        Assert.True(
            final.Capacity(GraphObservationStorage.CalendarPending)
                .Peak
            >= 2);

        Assert.Equal(2, final.Work(GraphObservationMetric.ProjectionRowsCopied));
    }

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
        var error = await Record.ExceptionAsync(async () =>
            output = await cursor.ReadAsync(1, TestContext.Current.CancellationToken));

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
        var error = await Record.ExceptionAsync(async () =>
            await cursor.ReadAsync(1, TestContext.Current.CancellationToken));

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

        var error = await Record.ExceptionAsync(async () =>
            await cursor.ReadAsync(1, TestContext.Current.CancellationToken));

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

    private static GraphExecutionScope Scope(
        GraphExecutionObservations observations,
        long limit = 128
    ) => new(
        new GraphQueryOptions
        {
            MaxRetainedSearchStates = limit,
            MaxExaminedTransitions = 0,
        },
        observations: observations,
        timeProvider: null,
        cancellationToken: TestContext.Current.CancellationToken);

    private static PreparedCalendarRecurrence ClockRule(
        DateTime day,
        GraphClockGap gap,
        GraphClockFold fold = GraphClockFold.Earlier
    ) => CalendarTestFixtures.Prepare(
        CalendarTestFixtures.ClockZone(),
        day,
        new GraphCalendarWindow.StartWithDuration(new TimeSpan(2, 15, 0), TimeSpan.FromMinutes(10)),
        gap: gap,
        fold: fold,
        bounds: new GraphRecurrenceBounds(1, null, null));

    private static async Task<(GraphJourneyTemporalRange[] Rows, GraphJourneyTemporalCoverage Coverage)> DrainAsync(
        GraphRecurrenceAvailabilitySource source,
        GraphTickRange demand,
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    )
    {
        execution.Retain(1, GraphRetainedRole.SourceCursor);
        IGraphJourneyAvailabilityCursor? cursor = null;
        Exception? failure = null;
        var rows = new List<GraphJourneyTemporalRange>();

        try
        {
            cursor = await source.OpenAsync(demand, execution, cancellationToken);

            while (await cursor.ReadAsync(8, cancellationToken) is { } batch)
            {
                using (batch)
                {
                    for (var index = 0; index < batch.Count; index++)
                    {
                        rows.Add(batch[index]);
                    }
                }
            }
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = await GraphReadCleanup.CaptureAsync(cursor, failure);
        failure = GraphReadCleanup.Release(execution, 1, failure, GraphRetainedRole.SourceCursor);
        GraphReadCleanup.Throw(failure);

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        return (rows.ToArray(), cursor!.Coverage);
    }

    /// <summary>Cancels at a real checkpoint only after the actual optional ledger contains a gap cell.</summary>
    private sealed class GapCancellationClock : TimeProvider
    {
        private readonly CancellationTokenSource _cancellation;
        private readonly GraphExecutionObservations _observations;

        internal GapCancellationClock(
            GraphExecutionObservations observations,
            CancellationTokenSource cancellation
        )
        {
            _observations = observations;
            _cancellation = cancellation;
        }

        internal bool SawZoneCell { get; private set; }

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp()
        {
            if (!SawZoneCell
                && _observations
                    .Capture()
                    .Role(GraphRetainedRole.ZoneCell)
                    .Current
                > 0)
            {
                SawZoneCell = true;
                _cancellation.Cancel();
            }

            return 0;
        }
    }
}
