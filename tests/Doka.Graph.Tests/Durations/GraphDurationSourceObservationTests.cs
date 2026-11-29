namespace Doka.Graph.Tests;

public sealed class GraphDurationSourceObservationTests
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
        // ReSharper disable JoinDeclarationAndInitializer
        IGraphDurationContributionCursor? cursor;
        GraphDurationContribution row;
        GraphExecutionObservations.Snapshot? held;

        // ReSharper restore JoinDeclarationAndInitializer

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
        var error = await Record.ExceptionAsync(async () =>
            output = await cursor.ReadAsync(1, TestContext.Current.CancellationToken));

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
    public async Task DrainAsync_AbsoluteProfile_BorrowsItsInputAndOwnsOnlyProjectedOutput()
    {
        // Arrange
        var profile = GraphDurationProfile.Create(
        [
            Constant(0, 1, 1), Constant(2, 3, 2), Constant(10, 11, 3),
        ]);

        var observations = new GraphExecutionObservations();
        var execution = Scope(observations, 16, TestContext.Current.CancellationToken);

        // Act
        var result = await DrainAsync(
            new GraphDurationProfileSource(profile),
            new GraphTickRange(0, 3),
            execution,
            cancellationToken: TestContext.Current.CancellationToken);

        var final = observations.Capture();

        // Assert
        AssertClosed(final, execution);
        Assert.Equal(
            new GraphDurationContribution[]
            {
                new(new GraphJourneyTemporalRange(0, 1), new GraphDurationFunction(1, 0, 1), BigInteger.Zero),
                new(new GraphJourneyTemporalRange(2, 3), new GraphDurationFunction(2, 0, 1), BigInteger.Zero),
            },
            result.Rows);

        Assert.True(result.Coverage.IsComplete);
        Assert.Equal(3, result.Coverage.ProvenUntilExclusive);
        Assert.Equal(3, profile.Count);
        Assert.Equal(2, final.Work(GraphObservationMetric.PreparedSectionsScanned));
        Assert.Equal(2, final.Work(GraphObservationMetric.ProjectionRowsCopied));
        Assert.Equal(
            0,
            final.Role(GraphRetainedRole.DurationWorkingRow)
                .Acquired);

        Assert.Equal(0, final.Work(GraphObservationMetric.DurationRowsCopied));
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
        var error = await Record.ExceptionAsync(async () =>
            output = await cursor.ReadAsync(2, TestContext.Current.CancellationToken));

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

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DrainAsync_RawSourceAgreement_UsesActualDiscreteValues(
        bool conflict
    )
    {
        // Arrange
        var start = conflict
            ? 1
            : 0;

        var first = new GraphDurationSection.Affine(
            new GraphTimeWindow(Utc(start), Utc(start + 1)),
            TimeSpan.Zero,
            Utc(0),
            1,
            3);

        var second = new GraphDurationSection.Affine(
            new GraphTimeWindow(Utc(start), Utc(start + 1)),
            TimeSpan.Zero,
            Utc(0),
            2,
            3);

        var source = new GraphRecurringDurationSource(
            GraphDurationContributionTests.Template(first, second),
            GraphDurationContributionTests.Rule(start, start + 1, 3, 1));

        var observations = new GraphExecutionObservations();
        var execution = Scope(observations, 32, TestContext.Current.CancellationToken);
        GraphDurationContribution[]? rows = null;

        // Act
        var error = await Record.ExceptionAsync(async () =>
            rows = (await DrainAsync(
                source,
                new GraphTickRange(start, start + 1),
                execution,
                cancellationToken: TestContext.Current.CancellationToken)).Rows);

        var final = observations.Capture();

        // Assert
        AssertClosed(final, execution);
        Assert.True(final.Work(GraphObservationMetric.DurationRowsValidated) > 0);
        Assert.True(final.Work(GraphObservationMetric.DurationAgreementChecks) > 0);

        if (conflict)
        {
            Assert.Equal(
                GraphDurationFailureReason.ConflictingSections,
                Assert.IsType<GraphDurationException>(error)
                    .DurationReason);

            Assert.Null(rows);
        }
        else
        {
            Assert.Null(error);
            var row = Assert.Single(Assert.IsType<GraphDurationContribution[]>(rows));
            Assert.Equal(new GraphJourneyTemporalRange(0, 1), row.Domain);
            Assert.Equal(new GraphDurationFunction(0, 1, 3), row.Function);
            Assert.Equal(BigInteger.Zero, row.OriginShift);
            Assert.Equal(BigInteger.Zero, GraphDurationArithmetic.EvaluateTicks(row.Function, 0, row.OriginShift));
        }
    }

    [Fact]
    public async Task DrainAsync_CalendarMask_DoesNotResetOriginalDurationPhase()
    {
        // Arrange
        var day = CalendarTestFixtures.Utc(2026, 1, 1);
        var start = day.AddHours(9);
        var rule = CalendarTestFixtures.Prepare(
            CalendarTestFixtures.UtcZone(),
            day,
            new GraphCalendarWindow.StartWithDuration(TimeSpan.FromHours(9), TimeSpan.FromTicks(10)),
            bounds: new GraphRecurrenceBounds(1, null, null));

        var template = GraphDurationContributionTests.Template(
            new GraphDurationSection.Affine(
                new GraphTimeWindow(Utc(0), Utc(10)),
                TimeSpan.FromTicks(10),
                Utc(0),
                1,
                1));

        var cuts = new ContributionCutProbe([new GraphJourneyTemporalRange(start.Ticks, start.Ticks + 4)]);
        var observations = new GraphExecutionObservations();
        var execution = Scope(observations, 64, TestContext.Current.CancellationToken);
        var source = new GraphRecurringDurationSource(template, rule, cuts);

        // Act
        var result = await DrainAsync(
            source,
            new GraphTickRange(start.Ticks, start.Ticks + 10),
            execution,
            cancellationToken: TestContext.Current.CancellationToken);

        var final = observations.Capture();

        // Assert
        AssertClosed(final, execution);
        var row = Assert.Single(result.Rows);
        Assert.Equal(new GraphJourneyTemporalRange(start.Ticks + 4, start.Ticks + 10), row.Domain);
        Assert.Equal(new BigInteger(start.Ticks), row.OriginShift);
        Assert.Equal(new GraphDurationFunction(10, 1, 1), row.Function);
        Assert.Equal(
            new BigInteger(14),
            GraphDurationArithmetic.EvaluateTicks(row.Function, start.Ticks + 4, row.OriginShift));

        Assert.True(result.Coverage.IsComplete);
        Assert.Equal(1, final.Work(GraphObservationMetric.CalendarOccurrencesAccepted));
        Assert.Equal(1, final.Work(GraphObservationMetric.ClockPartnersComposed));
        Assert.Equal(1, final.Work(GraphObservationMetric.CutsCopied));
        Assert.Equal(1, final.Work(GraphObservationMetric.PreparedSectionsScanned));
        Assert.True(
            final.Capacity(GraphObservationStorage.DurationRows)
                .Peak
            > 0);

        Assert.True(
            final.Capacity(GraphObservationStorage.CalendarPending)
                .Peak
            > 0);

        Assert.True(
            final.Role(GraphRetainedRole.CalendarOccurrence)
                .Peak
            >= 2);

        Assert.Equal(2, final.Work(GraphObservationMetric.ProjectionRowsCopied));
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
        var cursor =
            await source.OpenAsync(new GraphTickRange(0, 10), execution, TestContext.Current.CancellationToken);

        var error = await Record.ExceptionAsync(async () =>
            await cursor.ReadAsync(1, TestContext.Current.CancellationToken));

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

    [Fact]
    public async Task DrainAsync_WideRawCoefficient_ReportsSignedEncodingWidth()
    {
        // Arrange
        var source = new GraphRecurringDurationSource(
            GraphDurationContributionTests.Template(
                new GraphDurationSection.Affine(
                    new GraphTimeWindow(Utc(0), Utc(1)),
                    TimeSpan.FromTicks(long.MaxValue),
                    Utc(0),
                    1,
                    long.MaxValue)),
            GraphDurationContributionTests.Rule(0, 1, 2, 1));

        var observations = new GraphExecutionObservations();
        var execution = Scope(observations, 16, TestContext.Current.CancellationToken);

        // Act
        var result = await DrainAsync(
            source,
            new GraphTickRange(0, 1),
            execution,
            cancellationToken: TestContext.Current.CancellationToken);

        var final = observations.Capture();

        // Assert
        AssertClosed(final, execution);
        var row = Assert.Single(result.Rows);
        Assert.Equal(new GraphJourneyTemporalRange(0, 1), row.Domain);
        Assert.Equal(new GraphDurationFunction((Int128)long.MaxValue * long.MaxValue, 1, long.MaxValue), row.Function);
        Assert.Equal(BigInteger.Zero, row.OriginShift);
        Assert.Equal(
            16,
            final.Magnitude(GraphObservationNumeric.DurationCoefficient)
                .MaximumSignedBytes);

        Assert.True(
            final.Magnitude(GraphObservationNumeric.DurationCoefficient)
                .Observations
            >= 3);

        Assert.True(result.Coverage.IsComplete);
    }

    internal static void AssertClosed(
        GraphExecutionObservations.Snapshot snapshot,
        GraphExecutionScope execution
    )
    {
        GraphExecutionObservationsTests.AssertLedger(snapshot, 0, snapshot.ObservedPeak);
        Assert.Equal(
            0,
            snapshot.Role(GraphRetainedRole.Unclassified)
                .Acquired);

        Assert.True(execution.RetainedRecords is null or 0);

        foreach (var capacity in snapshot.Capacities)
        {
            Assert.Equal(0, capacity.Current);
        }
    }

    private static GraphExecutionScope Scope(
        GraphExecutionObservations observations,
        long? limit,
        CancellationToken cancellationToken
    ) => new(
        new GraphQueryOptions
        {
            MaxRetainedSearchStates = limit,
            MaxExaminedTransitions = 0,
        },
        observations: observations,
        timeProvider: null,
        cancellationToken: cancellationToken);

    private static DateTime Utc(
        long value
    ) => GraphDurationContributionTests.Utc(value);

    private static GraphDurationSection.Constant Constant(
        long start,
        long end,
        long ticks
    ) => new(new GraphTimeWindow(Utc(start), Utc(end)), TimeSpan.FromTicks(ticks));

    private static GraphRecurringDurationSource MinimalUtcSource() => new(
        GraphDurationContributionTests.Template(Constant(0, 1, 1)),
        GraphDurationContributionTests.Rule(0, 1, 2, 1001));

    private static GraphRecurringDurationSource CutSource(
        IGraphJourneyAvailabilitySource cuts
    ) => new(
        GraphDurationContributionTests.Template(Constant(0, 10, 1)),
        GraphDurationContributionTests.Rule(0, 10, 20, 1),
        cuts);

    private static async Task<(GraphDurationContribution[] Rows, GraphJourneyTemporalCoverage Coverage)> DrainAsync(
        IGraphDurationContributionSource source,
        GraphTickRange demand,
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    )
    {
        execution.Retain(1, GraphRetainedRole.SourceCursor);
        IGraphDurationContributionCursor? cursor = null;
        Exception? failure = null;
        var rows = new List<GraphDurationContribution>();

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
}
