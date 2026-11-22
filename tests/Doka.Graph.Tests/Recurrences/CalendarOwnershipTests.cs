namespace Doka.Graph.Tests;

public sealed class CalendarOwnershipTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(8)]
    [InlineData(16)]
    public async Task CollectAsync_EveryRetainedCapacityEither_CompletesOrFailsWithoutLeakingOwners(
        long capacity
    )
    {
        // Arrange
        var day = CalendarTestFixtures.Utc(2026, 1, 1);
        var rule = CalendarTestFixtures.Prepare(
            CalendarTestFixtures.UtcZone(),
            day,
            CalendarTestFixtures.Boundaries(9, 0, 10, 0),
            bounds: new GraphRecurrenceBounds(3, null, null));

        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = capacity },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var cursor = rule.Open(CalendarTestFixtures.Range(day, day.AddDays(4)), execution);
        GraphTickRange[]? result = null;

        // Act
        var failure = await Record.ExceptionAsync(async () =>
            result = await GraphRecurrenceTestFixtures.CollectAsync(
                cursor,
                1,
                cancellationToken: TestContext.Current.CancellationToken));

        await cursor.DisposeAsync();

        // Assert
        if (failure is null)
        {
            Assert.Equal(
                3,
                Assert.IsType<GraphTickRange[]>(result)
                    .Length);

            Assert.True(cursor.Coverage.IsComplete);
        }
        else
        {
            Assert.Equal(
                GraphBudgetKind.RetainedSearchStates,
                Assert.IsType<GraphBudgetExceededException>(failure)
                    .Budget);

            Assert.False(cursor.Coverage.IsComplete);
        }

        Assert.Equal(0, execution.RetainedRecords);
    }

    [Theory]
    [InlineData("GW012", true)]
    [InlineData("RC015", false)]
    [InlineData("RB018", false)]
    public async Task CollectAsync_NeededPrefixProof_CannotBecomeSuccessfulEmptyCoverageAtTimeBudgetEnd(
        string caseId,
        bool omitAll
    )
    {
        // Arrange
        var clock = new CountingClock();
        var execution = new GraphExecutionScope(
            new GraphQueryOptions
            {
                MaxElapsedTime = TimeSpan.FromTicks(100),
                MaxRetainedSearchStates = 64,
            },
            timeProvider: clock,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var rule = CalendarTestFixtures.Prepare(
            CalendarTestFixtures.UtcZone(),
            CalendarTestFixtures.Utc(1, 1, 1),
            omitAll
                ? CalendarTestFixtures.Boundaries(10, 0, 9, 0)
                : CalendarTestFixtures.Boundaries(9, 0, 10, 0),
            generated: GraphGeneratedWindowPolicy.SkipOccurrence,
            bounds: new GraphRecurrenceBounds(long.MaxValue, null, null));

        var request = CalendarTestFixtures.Range(
            CalendarTestFixtures.Utc(9999, 1, 1),
            CalendarTestFixtures.Utc(9999, 1, 2));

        var cursor = rule.Open(request, execution);

        // Act
        var failure = await Record.ExceptionAsync(async () =>
            await GraphRecurrenceTestFixtures.CollectAsync(
                cursor,
                1,
                cancellationToken: TestContext.Current.CancellationToken));

        await cursor.DisposeAsync();

        // Assert
        Assert.NotEmpty(caseId);
        Assert.Equal(
            GraphBudgetKind.ElapsedTime,
            Assert.IsType<GraphBudgetExceededException>(failure)
                .Budget);

        Assert.False(cursor.Coverage.IsComplete);
        Assert.Equal(request.StartInclusive, cursor.Coverage.ProvenUntilExclusive);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Fact]
    public async Task CollectAsync_CalendarIterations_DoNotConsumeGraphTransitionWorkOrConsultAnAbsentClockBudget()
    {
        // Arrange
        var clock = new GraphRecurrenceTestFixtures.ManualClock();
        var execution = new GraphExecutionScope(
            new GraphQueryOptions
            {
                MaxRetainedSearchStates = 64,
                MaxExaminedTransitions = 0,
            },
            timeProvider: clock,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var day = CalendarTestFixtures.Utc(2026, 1, 1);
        var rule = CalendarTestFixtures.Prepare(
            CalendarTestFixtures.UtcZone(),
            day,
            CalendarTestFixtures.Boundaries(9, 0, 10, 0),
            bounds: new GraphRecurrenceBounds(3, null, null));

        var cursor = rule.Open(CalendarTestFixtures.Range(day, day.AddDays(4)), execution);

        // Act
        var result = await GraphRecurrenceTestFixtures.CollectAsync(
            cursor,
            1,
            cancellationToken: TestContext.Current.CancellationToken);

        await cursor.DisposeAsync();

        // Assert
        Assert.Equal(3, result.Length);
        Assert.Equal(0, clock.Reads);
        Assert.Equal(0, execution.ExaminedTransitions);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Fact]
    public async Task ReadNextAsync_EmptyCalendarCoverage_NeedsNoRetainedRecordOrExceptionReader()
    {
        // Arrange
        var day = CalendarTestFixtures.Utc(2026, 1, 1);
        var rule = CalendarTestFixtures.Prepare(
            CalendarTestFixtures.UtcZone(),
            day,
            CalendarTestFixtures.Boundaries(9, 0, 10, 0));

        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 0 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var cuts = new ProbeRecurrenceExceptions(GraphWindowSet.Unbounded);
        var cursor = rule.Open(new GraphTickRange(day.Ticks, day.Ticks), execution, cuts);

        // Act
        var batch = await cursor.ReadNextAsync(1, TestContext.Current.CancellationToken);
        await cursor.DisposeAsync();

        // Assert
        Assert.Null(batch);
        Assert.True(cursor.Coverage.IsComplete);
        Assert.Equal(0, cuts.OpenCalls);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Fact]
    public async Task ReadNextAsync_ConsumerPause_ExpiresCalendarExecutionAndReleasesItsPendingQueue()
    {
        // Arrange
        var clock = new GraphRecurrenceTestFixtures.ManualClock();
        var execution = new GraphExecutionScope(
            new GraphQueryOptions
            {
                MaxElapsedTime = TimeSpan.FromTicks(10),
                MaxRetainedSearchStates = 64,
            },
            timeProvider: clock,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var day = CalendarTestFixtures.Utc(2026, 1, 1);
        var rule = CalendarTestFixtures.Prepare(
            CalendarTestFixtures.UtcZone(),
            day,
            CalendarTestFixtures.Boundaries(9, 0, 10, 0),
            bounds: new GraphRecurrenceBounds(3, null, null));

        var cursor = rule.Open(CalendarTestFixtures.Range(day, day.AddDays(4)), execution);

        // Act
        var first = await cursor.ReadNextAsync(1, TestContext.Current.CancellationToken);
        first!.Dispose();
        var before = cursor.Coverage;
        clock.Ticks = 10;
        var failure = await Record.ExceptionAsync(async () =>
            await cursor.ReadNextAsync(1, TestContext.Current.CancellationToken));

        await cursor.DisposeAsync();

        // Assert
        Assert.Equal(
            GraphBudgetKind.ElapsedTime,
            Assert.IsType<GraphBudgetExceededException>(failure)
                .Budget);

        Assert.Equal(before, cursor.Coverage);
        Assert.False(cursor.Coverage.IsComplete);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReadNextAsync_Cancellation_InterruptsSuspendedCalendarExceptionOpenOrRead(
        bool suspendRead
    )
    {
        // Arrange
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cuts = new ProbeRecurrenceExceptions(GraphWindowSet.Empty)
        {
            OpenGate = suspendRead
                ? null
                : gate,
            ReadGate = suspendRead
                ? gate
                : null,
        };

        var day = CalendarTestFixtures.Utc(2026, 1, 1);
        var rule = CalendarTestFixtures.Prepare(
            CalendarTestFixtures.UtcZone(),
            day,
            CalendarTestFixtures.Boundaries(9, 0, 10, 0),
            bounds: new GraphRecurrenceBounds(3, null, null));

        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 64 },
            cancellation.Token);

        var cursor = rule.Open(CalendarTestFixtures.Range(day, day.AddDays(4)), execution, cuts);

        // Act
        var pending = cursor
            .ReadNextAsync(1, cancellation.Token)
            .AsTask();

        var suspended = !pending.IsCompleted;

        // WHY: Keep the controlled cancellation point synchronous before observing or releasing the paused read and
        // its ownership state.
        // ReSharper disable once MethodHasAsyncOverload
        cancellation.Cancel();
        var failure = await Record.ExceptionAsync(async () => await pending);
        await cursor.DisposeAsync();

        // Assert
        Assert.True(suspended);
        Assert.Equal(
            cancellation.Token,
            Assert.IsType<OperationCanceledException>(failure, exactMatch: false)
                .CancellationToken);

        Assert.False(cursor.Coverage.IsComplete);
        Assert.Equal(0, cuts.LiveCursors);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Fact]
    public async Task ReadNextAsync_CalendarSourceAndExceptionCleanup_PreserveAllOriginalFaultObjects()
    {
        // Arrange
        var primary = new ArgumentException("calendar cut read");
        var sourceCleanup = new InvalidOperationException("calendar source cleanup");
        var cutCleanup = new ArgumentException("calendar cut cleanup");
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 64 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var day = CalendarTestFixtures.Utc(2026, 1, 1);
        var rule = CalendarTestFixtures.Prepare(
            CalendarTestFixtures.UtcZone(),
            day,
            CalendarTestFixtures.Boundaries(9, 0, 10, 0),
            bounds: new GraphRecurrenceBounds(3, null, null));

        var request = CalendarTestFixtures.Range(day, day.AddDays(4));
        var source = new ProbeRecurrenceRanges(new CalendarRecurrenceRangeSource(rule, request, execution))
        {
            DisposeFailure = sourceCleanup,
        };

        var cuts = new ProbeRecurrenceExceptions(GraphWindowSet.Empty)
        {
            ReadFailure = primary,
            DisposeFailure = cutCleanup,
        };

        var cursor = new GraphRecurrenceCursor(source, request, request, execution, cuts);

        // Act
        var failure = await Record.ExceptionAsync(async () =>
            await cursor.ReadNextAsync(1, TestContext.Current.CancellationToken));

        // Assert
        var failures = Assert
            .IsType<AggregateException>(failure)
            .Flatten()
            .InnerExceptions;

        Assert.Contains(failures, value => ReferenceEquals(value, primary));
        Assert.Contains(failures, value => ReferenceEquals(value, sourceCleanup));
        Assert.Contains(failures, value => ReferenceEquals(value, cutCleanup));
        Assert.Equal(3, failures.Count);
        Assert.True(cursor.CleanupFailed);
        Assert.False(cursor.Coverage.IsComplete);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Fact]
    public async Task CollectAsync_OnePreparedSnapshot_SupportsConcurrentIndependentOperationOwners()
    {
        // Arrange
        var day = CalendarTestFixtures.Utc(2026, 10, 25);
        var zone = CalendarTestFixtures.ClockZone();
        var rule = CalendarTestFixtures.Prepare(
            zone,
            day,
            CalendarTestFixtures.Boundaries(2, 15, 2, 45, pairing: GraphBoundaryPairing.Corresponding),
            fold: GraphClockFold.Both,
            bounds: new GraphRecurrenceBounds(1, null, null));

        var request = CalendarTestFixtures.Range(day, day.AddDays(1));
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var firstCuts = new ProbeRecurrenceExceptions(GraphWindowSet.Empty) { OpenGate = gate };
        var secondCuts = new ProbeRecurrenceExceptions(GraphWindowSet.Empty) { OpenGate = gate };
        var firstExecution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 4096 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var secondExecution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 4096 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var firstCursor = rule.Open(request, firstExecution, firstCuts);
        var secondCursor = rule.Open(request, secondExecution, secondCuts);

        // Act
        var firstPending = GraphRecurrenceTestFixtures.CollectAsync(
            firstCursor,
            1,
            cancellationToken: TestContext.Current.CancellationToken);

        var secondPending = GraphRecurrenceTestFixtures.CollectAsync(
            secondCursor,
            1,
            cancellationToken: TestContext.Current.CancellationToken);

        var overlapped = !firstPending.IsCompleted
            && !secondPending.IsCompleted
            && firstCuts.OpenCalls == 1
            && secondCuts.OpenCalls == 1;

        gate.SetResult();
        var results = await Task.WhenAll(firstPending, secondPending);
        await firstCursor.DisposeAsync();
        await secondCursor.DisposeAsync();

        // Assert
        Assert.True(overlapped);
        Assert.Same(zone, rule.Zone);
        Assert.Equal(results[0], results[1]);
        Assert.Equal(2, results[0].Length);
        Assert.Equal(0, firstExecution.RetainedRecords);
        Assert.Equal(0, secondExecution.RetainedRecords);
    }

    [Fact]
    public async Task ReadNextAsync_DistinctDemandCancellation_InterruptsCalendarHistoryInsideHasNext()
    {
        // Arrange
        using var demand = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var clock = new CancellationClock(demand, 20);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions
            {
                MaxElapsedTime = TimeSpan.FromDays(1),
                MaxRetainedSearchStates = 64,
            },
            timeProvider: clock,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var rule = CalendarTestFixtures.Prepare(
            CalendarTestFixtures.UtcZone(),
            CalendarTestFixtures.Utc(2026, 1, 1),
            CalendarTestFixtures.Boundaries(9, 0, 10, 0),
            bounds: new GraphRecurrenceBounds(long.MaxValue, null, null));

        var request = CalendarTestFixtures.Range(
            CalendarTestFixtures.Utc(2026, 4, 1),
            CalendarTestFixtures.Utc(2026, 4, 2));

        var cursor = rule.Open(request, execution);

        // Act
        var failure = await Record.ExceptionAsync(async () => await cursor.ReadNextAsync(1, demand.Token));
        await cursor.DisposeAsync();

        // Assert
        Assert.IsType<OperationCanceledException>(failure, exactMatch: false);

        // WHY: This counts deterministic checkpoints after cancellation, not wall-clock latency.
        // Replaying the remaining three-month prefix cannot satisfy this bounded-work assertion.
        Assert.InRange(clock.Reads, 20, 24);
        Assert.False(cursor.Coverage.IsComplete);
        Assert.Equal(request.StartInclusive, cursor.Coverage.ProvenUntilExclusive);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task ReadNextAsync_ScopeAndDistinctDemandTokensBoth_ReachSuspendedNativeWork(
        bool suspendRead,
        bool cancelScope
    )
    {
        // Arrange
        using var scopeCancellation = CancellationTokenSource.CreateLinkedTokenSource(
            TestContext.Current.CancellationToken);

        using var demandCancellation = CancellationTokenSource.CreateLinkedTokenSource(
            TestContext.Current.CancellationToken);

        var day = CalendarTestFixtures.Utc(2026, 1, 1);
        var rule = CalendarTestFixtures.Prepare(
            CalendarTestFixtures.UtcZone(),
            day,
            CalendarTestFixtures.Boundaries(9, 0, 10, 0),
            bounds: new GraphRecurrenceBounds(1, null, null));

        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 64 },
            scopeCancellation.Token);

        var cuts = new CancellationObservingExceptions(suspendRead);
        var cursor = rule.Open(CalendarTestFixtures.Range(day, day.AddDays(1)), execution, cuts);

        // Act
        var pending = cursor
            .ReadNextAsync(1, demandCancellation.Token)
            .AsTask();

        var suspended = !pending.IsCompleted;

        if (cancelScope)
        {
            // WHY: Keep the controlled cancellation point synchronous before observing or releasing the paused read
            // and its ownership state.
            // ReSharper disable once MethodHasAsyncOverload
            scopeCancellation.Cancel();
        }
        else
        {
            // WHY: Keep the controlled cancellation point synchronous before observing or releasing the paused read
            // and its ownership state.
            // ReSharper disable once MethodHasAsyncOverload
            demandCancellation.Cancel();
        }

        var nativeSawCancellation = (suspendRead
            ? cuts.ReadToken
            : cuts.OpenToken).IsCancellationRequested;

        cuts.Gate.TrySetResult();
        var failure = await Record.ExceptionAsync(async () => await pending);
        await cursor.DisposeAsync();

        // Assert
        Assert.True(suspended);
        Assert.True(nativeSawCancellation);
        Assert.IsType<OperationCanceledException>(failure, exactMatch: false);
        Assert.False(cursor.Coverage.IsComplete);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Fact]
    public async Task DrainAsync_ForwardGapReplacement_CanRequireUtcOrderingAcrossLaterOriginalDates()
    {
        // Arrange
        var zone = CalendarTestFixtures.Forward28HourJump();
        var anchor = CalendarTestFixtures.Utc(2026, 3, 28, 14);
        var rule = CalendarTestFixtures.Prepare(
            zone,
            anchor,
            new GraphCalendarWindow.StartWithDuration(TimeSpan.FromHours(12), TimeSpan.FromHours(1)),
            gap: GraphClockGap.ShiftForward,
            bounds: new GraphRecurrenceBounds(3, null, null));

        var leftOffset = zone.Zone.GetUtcOffset(CalendarTestFixtures.Utc(2026, 3, 28, 23, 59, 59));
        var rightOffset = zone.Zone.GetUtcOffset(CalendarTestFixtures.Utc(2026, 3, 29));

        // Act
        var result = await CalendarTestFixtures.DrainAsync(
            rule,
            CalendarTestFixtures.Range(CalendarTestFixtures.Utc(2026, 3, 28), CalendarTestFixtures.Utc(2026, 4, 2)),
            cuts: null,
            batchSize: 1,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(TimeSpan.FromHours(-14), leftOffset);
        Assert.Equal(TimeSpan.FromHours(14), rightOffset);
        Assert.Equal(CalendarTestFixtures.Local(2026, 3, 28), rule.AnchorLocalDate);
        Assert.Equal(
            new[]
            {
                CalendarTestFixtures.Range(
                    CalendarTestFixtures.Utc(2026, 3, 29, 2),
                    CalendarTestFixtures.Utc(2026, 3, 29, 3)),
                CalendarTestFixtures.Range(
                    CalendarTestFixtures.Utc(2026, 3, 29, 22),
                    CalendarTestFixtures.Utc(2026, 3, 29, 23)),
                CalendarTestFixtures.Range(
                    CalendarTestFixtures.Utc(2026, 3, 30, 2),
                    CalendarTestFixtures.Utc(2026, 3, 30, 3)),
            },
            result.Ranges);

        Assert.True(result.Coverage.IsComplete);
        Assert.Equal(0, result.Retained);
    }

    private sealed class CountingClock : TimeProvider
    {
        private long _ticks;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => _ticks++;
    }

    private sealed class CancellationClock : TimeProvider
    {
        private readonly int _cancelAt;
        private readonly CancellationTokenSource _cancellation;

        public CancellationClock(
            CancellationTokenSource cancellation,
            int cancelAt
        )
        {
            _cancellation = cancellation;
            _cancelAt = cancelAt;
        }

        internal int Reads { get; private set; }

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp()
        {
            Reads++;

            if (Reads == _cancelAt)
            {
                _cancellation.Cancel();
            }

            return 0;
        }
    }

    private sealed class CancellationObservingExceptions : IGraphRecurrenceExceptionSource
    {
        private readonly GraphWindowSetExceptionSource _inner = new(GraphWindowSet.Empty, 1);

        public CancellationObservingExceptions(
            bool suspendRead
        )
        {
            SuspendRead = suspendRead;
        }

        private bool SuspendRead { get; }

        internal TaskCompletionSource Gate { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal CancellationToken OpenToken { get; private set; }
        internal CancellationToken ReadToken { get; private set; }

        public async ValueTask<IGraphRecurrenceExceptionCursor> OpenAsync(
            GraphTickRange coverage,
            GraphExecutionScope execution,
            CancellationToken cancellationToken
        )
        {
            OpenToken = cancellationToken;

            if (!SuspendRead)
            {
                await Gate.Task.WaitAsync(cancellationToken);
            }

            var inner = await _inner.OpenAsync(coverage, execution, cancellationToken);

            return new Cursor(this, inner);
        }

        private sealed class Cursor
            : IGraphRecurrenceExceptionCursor
        {
            private readonly IGraphRecurrenceExceptionCursor _inner;
            private readonly CancellationObservingExceptions _owner;

            public Cursor(
                CancellationObservingExceptions owner,
                IGraphRecurrenceExceptionCursor inner
            )
            {
                _owner = owner;
                _inner = inner;
            }

            public async ValueTask<GraphWindowBatch?> ReadAsync(
                CancellationToken cancellationToken
            )
            {
                _owner.ReadToken = cancellationToken;

                if (_owner.SuspendRead)
                {
                    await _owner.Gate.Task.WaitAsync(cancellationToken);
                }

                return await _inner.ReadAsync(cancellationToken);
            }

            public ValueTask DisposeAsync() => _inner.DisposeAsync();
        }
    }
}
