namespace Doka.Graph.Tests;

public sealed partial class GraphRecurrenceOwnershipTests
{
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
}
