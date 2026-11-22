namespace Doka.Graph.Tests;

public sealed class GraphRecurrenceOwnershipTests
{
    [Fact]
    public async Task ReadNextAsync_EmptyCoverage_CompletesWithoutProjectionOrExceptionReaderAtZeroCapacity()
    {
        // Arrange
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 0 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var source = new ProbeRecurrenceRanges(new GraphRecurrenceSegment(0, 10));
        var exceptions = new ProbeRecurrenceExceptions(GraphWindowSet.Unbounded);
        var request = new GraphTickRange(5, 5);
        var cursor = new GraphRecurrenceCursor(source, request, request, execution, exceptions);

        // Act
        var batch = await cursor.ReadNextAsync(1, TestContext.Current.CancellationToken);
        await cursor.DisposeAsync();

        // Assert
        Assert.Null(batch);
        Assert.True(cursor.Coverage.IsComplete);
        Assert.Equal(5, cursor.Coverage.ProvenUntilExclusive);
        Assert.Equal(0, source.ReadCalls);
        Assert.Equal(0, exceptions.OpenCalls);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Fact]
    public async Task ReadNextAsync_SourceRecord_IsNotConstructedBeforeItsReservationSucceeds()
    {
        // Arrange
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 0 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var source = new ProbeRecurrenceRanges(new GraphRecurrenceSegment(0, 10));
        var request = new GraphTickRange(0, 10);
        var cursor = new GraphRecurrenceCursor(source, request, request, execution);

        // Act
        var error = await Record.ExceptionAsync(async () =>
            await cursor.ReadNextAsync(1, TestContext.Current.CancellationToken));

        // Assert
        Assert.IsType<GraphBudgetExceededException>(error);
        Assert.Equal(0, source.ReadCalls);
        Assert.Equal(1, source.DisposeCalls);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.False(cursor.Coverage.IsComplete);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public async Task ReadNextAsync_PositiveCapacityFailure_ReleasesCurrentLookaheadAndAnyUnhandedOutputHeader(
        long capacity
    )
    {
        // Arrange
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = capacity },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var source = new ProbeRecurrenceRanges(
            new GraphRecurrenceSegment(0, 1),
            new GraphRecurrenceSegment(4, 5));

        var request = new GraphTickRange(0, 8);
        var cursor = new GraphRecurrenceCursor(source, request, request, execution);
        var before = cursor.Coverage;

        // Act
        var error = await Record.ExceptionAsync(async () =>
            await cursor.ReadNextAsync(2, TestContext.Current.CancellationToken));

        // Assert
        Assert.Equal(
            GraphBudgetKind.RetainedSearchStates,
            Assert.IsType<GraphBudgetExceededException>(error)
                .Budget);

        Assert.Equal(2, source.ReadCalls);
        Assert.Equal(1, source.DisposeCalls);
        Assert.Equal(before, cursor.Coverage);
        Assert.False(cursor.Coverage.IsComplete);
        Assert.False(cursor.CleanupFailed);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Fact]
    public async Task ReadNextAsync_EofProof_SucceedsAtExactRetainedCapacityWithoutAnotherBatch()
    {
        // Arrange
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 3 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var rule = GraphRecurrencePreparation.Prepare(GraphRecurrenceTestFixtures.Rule(0, 1, 2, 1));
        var cursor = rule.Open(new GraphTickRange(0, 2), execution);

        // Act
        var batch = await cursor.ReadNextAsync(1, TestContext.Current.CancellationToken);
        execution.Retain(1);
        var atProof = execution.RetainedRecords;
        var eof = await cursor.ReadNextAsync(1, TestContext.Current.CancellationToken);
        execution.Release(1);
        batch!.Dispose();
        await cursor.DisposeAsync();

        // Assert
        Assert.Equal(3, atProof);
        Assert.Null(eof);
        Assert.True(cursor.Coverage.IsComplete);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReadNextAsync_FinalNoncontributingSource_WorkCannotHideTimeOrCancellationBeforeEof(
        bool cancel
    )
    {
        // Arrange
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var clock = new GraphRecurrenceTestFixtures.ManualClock();
        var execution = new GraphExecutionScope(
            new GraphQueryOptions
            {
                MaxElapsedTime = TimeSpan.FromTicks(10),
                MaxRetainedSearchStates = 8,
            },
            clock,
            observations: null,
            cancellationToken: cancellation.Token);

        var source = new ProbeRecurrenceRanges(new GraphRecurrenceSegment(-10, -1));
        source.BeforeRead = () =>
        {
            if (cancel)
            {
                // WHY: The awaited recurrence read invokes this hook inline before the cancellation source is disposed.
                // ReSharper disable once AccessToDisposedClosure
                cancellation.Cancel();
            }
            else
            {
                clock.Ticks = 10;
            }
        };

        var request = new GraphTickRange(0, 1);
        var cursor = new GraphRecurrenceCursor(source, request, request, execution);
        var before = cursor.Coverage;

        // Act
        var error = await Record.ExceptionAsync(async () => await cursor.ReadNextAsync(1, cancellation.Token));

        // Assert
        if (cancel)
        {
            Assert.Equal(
                cancellation.Token,
                Assert.IsType<OperationCanceledException>(error, exactMatch: false)
                    .CancellationToken);
        }
        else
        {
            Assert.Equal(
                GraphBudgetKind.ElapsedTime,
                Assert.IsType<GraphBudgetExceededException>(error)
                    .Budget);
        }

        Assert.Equal(before, cursor.Coverage);
        Assert.False(cursor.Coverage.IsComplete);
        Assert.Equal(1, source.ReadCalls);
        Assert.Equal(1, source.DisposeCalls);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Fact]
    public async Task ReadNextAsync_ConsumerPause_ExpiresSharedTimeWithoutAdvancingReportedCoverage()
    {
        // Arrange
        var clock = new GraphRecurrenceTestFixtures.ManualClock();
        var execution = new GraphExecutionScope(
            new GraphQueryOptions
            {
                MaxElapsedTime = TimeSpan.FromTicks(10),
                MaxRetainedSearchStates = 16,
            },
            timeProvider: clock,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var rule = GraphRecurrencePreparation.Prepare(GraphRecurrenceTestFixtures.Rule(0, 2, 4, 3));
        var cursor = rule.Open(new GraphTickRange(0, 12), execution);

        // Act
        var first = await cursor.ReadNextAsync(1, TestContext.Current.CancellationToken);
        first!.Dispose();
        var before = cursor.Coverage;
        clock.Ticks = 10;
        var error = await Record.ExceptionAsync(async () =>
            await cursor.ReadNextAsync(1, TestContext.Current.CancellationToken));

        // Assert
        Assert.Equal(
            GraphBudgetKind.ElapsedTime,
            Assert.IsType<GraphBudgetExceededException>(error)
                .Budget);

        Assert.Equal(before, cursor.Coverage);
        Assert.Equal(2, before.ProvenUntilExclusive);
        Assert.False(cursor.Coverage.IsComplete);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Fact]
    public async Task CollectAsync_AbsentTimeBudget_NeverConsultsTheSuppliedClock()
    {
        // Arrange
        var clock = new GraphRecurrenceTestFixtures.ManualClock();
        var execution = new GraphExecutionScope(
            new GraphQueryOptions
            {
                MaxRetainedSearchStates = 16,
                MaxExaminedTransitions = 0,
            },
            timeProvider: clock,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var rule = GraphRecurrencePreparation.Prepare(GraphRecurrenceTestFixtures.Rule(0, 2, 4, 3));
        var cursor = rule.Open(new GraphTickRange(0, 12), execution);

        // Act
        var result = await GraphRecurrenceTestFixtures.CollectAsync(
            cursor,
            1,
            cancellationToken: TestContext.Current.CancellationToken);

        await cursor.DisposeAsync();

        // Assert
        Assert.Equal(0, clock.Reads);
        Assert.Equal(0, execution.ExaminedTransitions);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(new[] { new GraphTickRange(0, 2), new GraphTickRange(4, 6), new GraphTickRange(8, 10) }, result);
    }

    [Fact]
    public async Task ReadNextAsync_CancellationAfterAHandoff_KeepsTheLastProvedPrefixAndReleasesPendingState()
    {
        // Arrange
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 16 },
            cancellation.Token);

        var rule = GraphRecurrencePreparation.Prepare(GraphRecurrenceTestFixtures.Rule(0, 2, 4, 3));
        var cursor = rule.Open(new GraphTickRange(0, 12), execution);

        // Act
        var first = await cursor.ReadNextAsync(1, cancellation.Token);
        first!.Dispose();
        var before = cursor.Coverage;

        // WHY: Keep the controlled cancellation point synchronous before observing or releasing the paused read and
        // its ownership state.
        // ReSharper disable once MethodHasAsyncOverload
        cancellation.Cancel();
        var error = await Record.ExceptionAsync(async () => await cursor.ReadNextAsync(1, cancellation.Token));

        // Assert
        Assert.Equal(
            cancellation.Token,
            Assert.IsType<OperationCanceledException>(error, exactMatch: false)
                .CancellationToken);

        Assert.Equal(before, cursor.Coverage);
        Assert.False(cursor.Coverage.IsComplete);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Fact]
    public async Task ReadNextAsync_PreviouslyReturnedBatch_RemainsStableDuringLaterReads()
    {
        // Arrange
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 32 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var rule = GraphRecurrencePreparation.Prepare(GraphRecurrenceTestFixtures.Rule(0, 2, 4, 3));
        var cursor = rule.Open(new GraphTickRange(0, 12), execution);

        // Act
        var first = await cursor.ReadNextAsync(1, TestContext.Current.CancellationToken);
        var second = await cursor.ReadNextAsync(1, TestContext.Current.CancellationToken);
        var earlier = first![0];
        var later = second![0];
        first.Dispose();
        second.Dispose();
        await cursor.DisposeAsync();

        // Assert
        Assert.Equal(new GraphTickRange(0, 2), earlier);
        Assert.Equal(new GraphTickRange(4, 6), later);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Fact]
    public void Append_InvalidBatchAppend_CompensatesReservationAndRetainsItsAdministrationOnly()
    {
        // Arrange
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 4 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var batch = new GraphWindowBatch(execution, 1);

        // Act
        // WHY: Record.Exception completes this callback before batch is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var error = Record.Exception(() => batch.Append(2, 1));
        var afterFailure = execution.RetainedRecords;
        var committed = batch.Count;
        batch.Dispose();

        // Assert
        Assert.IsType<ArgumentOutOfRangeException>(error);
        Assert.Equal(1, afterFailure);
        Assert.Equal(0, committed);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Fact]
    public async Task ReadNextAsync_ReadAndBothCleanupFailures_PreserveEveryOriginalExceptionObject()
    {
        // Arrange
        var primary = new ArgumentException("read");
        var nativeCleanup = new InvalidOperationException("native cleanup");
        var sourceCleanup = new ArgumentException("source cleanup");
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 16 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var source = new ProbeRecurrenceRanges(new GraphRecurrenceSegment(0, 10))
        {
            DisposeFailure = sourceCleanup,
        };

        var cuts = new ProbeRecurrenceExceptions(GraphWindowSet.Empty)
        {
            ReadFailure = primary,
            DisposeFailure = nativeCleanup,
        };

        var request = new GraphTickRange(0, 10);
        var cursor = new GraphRecurrenceCursor(source, request, request, execution, cuts);

        // Act
        var error = await Record.ExceptionAsync(async () =>
            await cursor.ReadNextAsync(1, TestContext.Current.CancellationToken));

        // Assert
        var failures = Assert
            .IsType<AggregateException>(error)
            .Flatten()
            .InnerExceptions;

        Assert.Contains(failures, failure => ReferenceEquals(failure, primary));
        Assert.Contains(failures, failure => ReferenceEquals(failure, nativeCleanup));
        Assert.Contains(failures, failure => ReferenceEquals(failure, sourceCleanup));
        Assert.Equal(3, failures.Count);
        Assert.True(cursor.CleanupFailed);
        Assert.Equal(1, source.DisposeCalls);
        Assert.Equal(1, cuts.DisposeCalls);
        Assert.Equal(0, cuts.LiveCursors);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, cursor.Coverage.ProvenUntilExclusive);
    }

    [Fact]
    public async Task ReadNextAsync_LaterExceptionReadFailureDiscardsBufferedOutputAnd_DoesNotCommitItsWatermark()
    {
        // Arrange
        var primary = new ArgumentException("second native read");
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 16 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        long? retainedAtFailure = null;
        var cuts = new ProbeRecurrenceExceptions(GraphRecurrenceTestFixtures.Cuts(2, 4, 6, 8))
        {
            ReadFailure = primary,
            ReadFailureOnCall = 2,
            BeforeReadFailure = () => retainedAtFailure = execution.RetainedRecords,
        };

        var rule = GraphRecurrencePreparation.Prepare(GraphRecurrenceTestFixtures.Rule(0, 10, 20, 1));
        var cursor = rule.Open(new GraphTickRange(0, 12), execution, cuts);
        var before = cursor.Coverage;

        // Act
        var error = await Record.ExceptionAsync(async () =>
            await cursor.ReadNextAsync(2, TestContext.Current.CancellationToken));

        // Assert
        Assert.Same(primary, error);

        // WHY: Remainder1 + output administration/row2 + shared cut administration1 + source cursor1 = 5.
        Assert.Equal(5, retainedAtFailure);
        Assert.Equal(2, cuts.ReadCalls);
        Assert.Equal(before, cursor.Coverage);
        Assert.False(cursor.Coverage.IsComplete);
        Assert.Equal(1, cuts.DisposeCalls);
        Assert.Equal(0, cuts.LiveCursors);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Theory]
    [InlineData(6L, false)]
    [InlineData(7L, true)]
    public async Task ReadNextAsync_SharedCutAdministration_KeepsTheFirstPrefixOverlapHonest(
        long capacity,
        bool reachesSecondRead
    )
    {
        // Arrange
        var primary = new ArgumentException("second native read");
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = capacity },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        long? retainedAtFailure = null;
        var cuts = new ProbeRecurrenceExceptions(GraphRecurrenceTestFixtures.Cuts(2, 4, 6, 8))
        {
            ReadFailure = primary,
            ReadFailureOnCall = 2,
            BeforeReadFailure = () => retainedAtFailure = execution.RetainedRecords,
        };

        var rule = GraphRecurrencePreparation.Prepare(GraphRecurrenceTestFixtures.Rule(0, 10, 20, 1));
        var cursor = rule.Open(new GraphTickRange(0, 12), execution, cuts);
        var before = cursor.Coverage;
        GraphWindowBatch? output = null;

        // Act
        var error = await Record.ExceptionAsync(async () =>
            output = await cursor.ReadNextAsync(2, TestContext.Current.CancellationToken));

        await cursor.DisposeAsync();

        // Assert
        if (reachesSecondRead)
        {
            Assert.Same(primary, error);
            Assert.Equal(5, retainedAtFailure);
            Assert.Equal(2, cuts.ReadCalls);
            Assert.Equal(7, execution.PeakRetainedRecords);
        }
        else
        {
            // WHY: Remainder1 + cut/source administration2 + input batch/row2 + output batch/row2 = 7.
            Assert.Equal(
                GraphBudgetKind.RetainedSearchStates,
                Assert.IsType<GraphBudgetExceededException>(error)
                    .Budget);

            Assert.Null(retainedAtFailure);
            Assert.Equal(1, cuts.ReadCalls);
            Assert.Equal(6, execution.PeakRetainedRecords);
        }

        Assert.Null(output);
        Assert.Equal(before, cursor.Coverage);
        Assert.False(cursor.Coverage.IsComplete);
        Assert.Equal(1, cuts.DisposeCalls);
        Assert.Equal(0, cuts.LiveCursors);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Fact]
    public async Task ReadNextAsync_SoleCleanupBudgetFault_RemainsTheOriginalFailureInsteadOfSuccessfulEof()
    {
        // Arrange
        var cleanup = new GraphBudgetExceededException(
            GraphBudgetKind.ElapsedTime,
            new GraphQueryOptions { MaxElapsedTime = TimeSpan.Zero },
            "Independent cleanup budget marker.");

        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 16 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var rule = GraphRecurrencePreparation.Prepare(GraphRecurrenceTestFixtures.Rule(0, 5, 10, 1));
        var cuts = new ProbeRecurrenceExceptions(GraphWindowSet.Empty) { DisposeFailure = cleanup };
        var cursor = rule.Open(new GraphTickRange(0, 6), execution, cuts);

        // Act
        var error = await Record.ExceptionAsync(async () =>
            await cursor.ReadNextAsync(1, TestContext.Current.CancellationToken));

        // Assert
        Assert.Same(cleanup, error);
        Assert.True(cursor.CleanupFailed);
        Assert.False(cursor.Coverage.IsComplete);
        Assert.Equal(0, cursor.Coverage.ProvenUntilExclusive);
        Assert.Equal(0, cuts.LiveCursors);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReadNextAsync_Cancellation_InterruptsActuallySuspendedExceptionOpeningOrReading(
        bool suspendRead
    )
    {
        // Arrange
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 16 },
            cancellation.Token);

        var cuts = new ProbeRecurrenceExceptions(GraphWindowSet.Empty)
        {
            OpenGate = suspendRead
                ? null
                : gate,
            ReadGate = suspendRead
                ? gate
                : null,
        };

        var rule = GraphRecurrencePreparation.Prepare(GraphRecurrenceTestFixtures.Rule(0, 5, 10, 1));
        var cursor = rule.Open(new GraphTickRange(0, 6), execution, cuts);

        // Act
        var pending = cursor
            .ReadNextAsync(1, cancellation.Token)
            .AsTask();

        var wasSuspended = !pending.IsCompleted;

        // WHY: Keep the controlled cancellation point synchronous before observing or releasing the paused read and
        // its ownership state.
        // ReSharper disable once MethodHasAsyncOverload
        cancellation.Cancel();
        var error = await Record.ExceptionAsync(async () => await pending);

        // Assert
        Assert.True(wasSuspended);
        Assert.Equal(
            cancellation.Token,
            Assert.IsType<OperationCanceledException>(error, exactMatch: false)
                .CancellationToken);

        Assert.Equal(1, cuts.OpenCalls);
        Assert.Equal(
            suspendRead
                ? 1
                : 0,
            cuts.DisposeCalls);

        Assert.False(cuts.ReadInProgress);
        Assert.Equal(0, cuts.LiveCursors);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Fact]
    public async Task ReadNextAsync_EarlyDisposal_AwaitsNativeCleanupAndReleasesEveryRemainingRecord()
    {
        // Arrange
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 16 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var cuts = new ProbeRecurrenceExceptions(GraphRecurrenceTestFixtures.Cuts(2, 4)) { DisposeGate = gate };
        var rule = GraphRecurrencePreparation.Prepare(GraphRecurrenceTestFixtures.Rule(0, 10, 20, 1));
        var cursor = rule.Open(new GraphTickRange(0, 12), execution, cuts);

        // Act
        var first = await cursor.ReadNextAsync(1, TestContext.Current.CancellationToken);
        first!.Dispose();
        var disposal = cursor
            .DisposeAsync()
            .AsTask();

        var awaitedCleanup = cuts.DisposeStarted && !disposal.IsCompleted;
        gate.SetResult();
        await disposal;

        // Assert
        Assert.True(awaitedCleanup);
        Assert.Equal(1, cuts.DisposeCalls);
        Assert.Equal(0, cuts.LiveCursors);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.False(cursor.Coverage.IsComplete);
    }

    [Fact]
    public async Task CollectAsync_ExceptionReader_IsBoundedAndClosedBeforeFurtherSourceWork()
    {
        // Arrange
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 16 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var cuts = new ProbeRecurrenceExceptions(GraphRecurrenceTestFixtures.Cuts(1, 2, 5, 6));
        var source = new ProbeRecurrenceRanges(
            new GraphRecurrenceSegment(0, 3),
            new GraphRecurrenceSegment(4, 7),
            new GraphRecurrenceSegment(8, 11));

        source.BeforeRead = () => Assert.False(cuts.ReadInProgress);
        var request = new GraphTickRange(0, 12);
        var cursor = new GraphRecurrenceCursor(source, request, request, execution, cuts);

        // Act
        var result = await GraphRecurrenceTestFixtures.CollectAsync(
            cursor,
            1,
            cancellationToken: TestContext.Current.CancellationToken);

        await cursor.DisposeAsync();

        // Assert
        Assert.Equal(
            new[]
            {
                new GraphTickRange(0, 1),
                new GraphTickRange(2, 3),
                new GraphTickRange(4, 5),
                new GraphTickRange(6, 7),
                new GraphTickRange(8, 11),
            },
            result);

        Assert.Equal(1, cuts.OpenCalls);
        Assert.Equal(3, cuts.ReadCalls);
        Assert.Equal(1, cuts.DisposeCalls);
        Assert.Equal(0, execution.RetainedRecords);
    }
}
