namespace Doka.Graph.Tests;

public sealed partial class CalendarOwnershipTests
{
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
}
