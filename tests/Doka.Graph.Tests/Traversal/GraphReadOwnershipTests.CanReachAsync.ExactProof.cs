namespace Doka.Graph.Tests;

public sealed partial class GraphReadOwnershipTests
{
    [Fact]
    public async Task CanReachAsync_ExactProof_CanFinishAtBothCardinalLimitsWithoutAnEofAllocation()
    {
        // Arrange
        var source = new GraphReadSourceFixture<int>(s_nodesZeroOneTwo, new[] { new TestEdge<int>(1, 0, 1) })
        {
            BatchSize = 1,
        };

        var traversal = new GraphTraversal<string, int, int>(source);
        var options = new GraphQueryOptions
        {
            MaxRetainedSearchStates = 7,
            MaxExaminedTransitions = 1,
        };

        // Act
        var reachable = await traversal.CanReachAsync(
            0,
            2,
            options: options,
            direction: GraphTraversalDirection.Forward,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.False(reachable);
        Assert.Equal(1, source.LastExecution!.ExaminedTransitions);
        Assert.Equal(0, source.LastExecution.RetainedRecords);
        Assert.Equal(1, source.ProjectedRows);
        Assert.Equal(3, source.ReadCalls);
    }

    [Fact]
    public async Task CanReachAsync_BooleanSearch_NeedsNoPredecessorArena()
    {
        // Arrange
        var source = new GraphReadSourceFixture<int>(s_nodesZeroOne, new[] { new TestEdge<int>(1, 0, 1) })
        {
            BatchSize = 1,
        };

        var traversal = new GraphTraversal<string, int, int>(source);
        var options = new GraphQueryOptions { MaxRetainedSearchStates = 7 };

        // Act
        var reachable = await traversal.CanReachAsync(
            0,
            1,
            options: options,
            direction: GraphTraversalDirection.Forward,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.True(reachable);
        Assert.Equal(0, source.LastExecution!.RetainedRecords);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CanReachAsync_RejectedTransition_IsChargedExactlyOnceAtItsActualExaminingStage(
        bool chargeInSource
    )
    {
        // Arrange
        var source = new GraphReadSourceFixture<int>(
            s_nodesZeroOne,
            new[] { new TestEdge<int>(1, 0, 1, IsAdmitted: false) })
        {
            ChargeInSource = chargeInSource,
        };

        var traversal = new GraphTraversal<string, int, int>(source);
        var options = new GraphQueryOptions { MaxExaminedTransitions = 1 };

        // Act
        var reachable = await traversal.CanReachAsync(
            0,
            1,
            options: options,
            direction: GraphTraversalDirection.Forward,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.False(reachable);
        Assert.Equal(1, source.LastExecution!.ExaminedTransitions);
    }

    [Fact]
    public async Task CanReachAsync_AReadFaultAndCursorCleanupFault_RetainBothOriginalObjects()
    {
        // Arrange
        var primary = new InvalidOperationException("read");
        var cleanup = new InvalidOperationException("dispose");
        var source = new GraphReadSourceFixture<int>(s_nodesZeroOne, new[] { new TestEdge<int>(1, 0, 1) })
        {
            ReadFailure = primary,
            DisposeFailure = cleanup,
        };

        var traversal = new GraphTraversal<string, int, int>(source);

        // Act
        var failure = await Record.ExceptionAsync(async () =>
            await traversal.CanReachAsync(
                0,
                1,
                direction: GraphTraversalDirection.Forward,
                options: null,
                cancellationToken: TestContext.Current.CancellationToken));

        // Assert
        var aggregate = Assert.IsType<AggregateException>(failure);
        Assert.Collection(
            aggregate.InnerExceptions,
            value => Assert.Same(primary, value),
            value => Assert.Same(cleanup, value));

        Assert.Equal(0, source.LiveCursors);
    }

    [Fact]
    public async Task CanReachAsync_Failed_OpenReturnsCursorReservationAndActiveFrontierOwnership()
    {
        // Arrange
        var original = new InvalidOperationException("open");
        var source = new GraphReadSourceFixture<int>(s_nodesZeroOne, Array.Empty<TestEdge<int>>())
        {
            OpenFailure = original,
        };

        var traversal = new GraphTraversal<string, int, int>(source);
        var options = new GraphQueryOptions { MaxRetainedSearchStates = 100 };

        // Act
        var failure = await Record.ExceptionAsync(async () =>
            await traversal.CanReachAsync(
                0,
                1,
                options: options,
                direction: GraphTraversalDirection.Forward,
                cancellationToken: TestContext.Current.CancellationToken));

        // Assert
        Assert.Same(original, failure);
        Assert.Equal(0, source.LastExecution!.RetainedRecords);
        Assert.Equal(0, source.DisposeCalls);
    }

    [Fact]
    public async Task CanReachAsync_CancellationDuringSuspended_OpenReleasesItsReservedRecord()
    {
        // Arrange
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var entered = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var gate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var source = new GraphReadSourceFixture<int>(s_nodesZeroOne, Array.Empty<TestEdge<int>>())
        {
            OpenPause = async cancellationToken =>
            {
                entered.SetResult(true);
                await gate.Task.WaitAsync(cancellationToken);
            },
        };

        var traversal = new GraphTraversal<string, int, int>(source);
        var options = new GraphQueryOptions { MaxRetainedSearchStates = 100 };

        // Act
        var operation = traversal.CanReachAsync(
            0,
            1,
            options: options,
            direction: GraphTraversalDirection.Forward,
            cancellationToken: cancellation.Token);

        await entered.Task.WaitAsync(TestContext.Current.CancellationToken);
        var heldDuringOpen = source.LastExecution!.RetainedRecords;

        // WHY: Keep the controlled cancellation point synchronous before observing or releasing the paused read and
        // its ownership state.
        // ReSharper disable once MethodHasAsyncOverload
        cancellation.Cancel();
        var failure = await Record.ExceptionAsync(async () => await operation);

        // Assert
        Assert.IsType<OperationCanceledException>(failure, exactMatch: false);
        Assert.Equal(3, heldDuringOpen);
        Assert.Equal(0, source.LastExecution.RetainedRecords);
        Assert.Equal(0, source.DisposeCalls);
    }

    [Fact]
    public async Task CanReachAsync_CancellationDuringSuspendedRead_ClosesTheCursorAndReleasesAllRecords()
    {
        // Arrange
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var entered = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var gate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var source = new GraphReadSourceFixture<int>(s_nodesZeroOne, new[] { new TestEdge<int>(1, 0, 1) })
        {
            ReadPause = async cancellationToken =>
            {
                entered.SetResult(true);
                await gate.Task.WaitAsync(cancellationToken);
            },
        };

        var traversal = new GraphTraversal<string, int, int>(source);
        var options = new GraphQueryOptions { MaxRetainedSearchStates = 100 };

        // Act
        var operation = traversal.CanReachAsync(
            0,
            1,
            options: options,
            direction: GraphTraversalDirection.Forward,
            cancellationToken: cancellation.Token);

        await entered.Task.WaitAsync(TestContext.Current.CancellationToken);
        var heldDuringRead = source.LastExecution!.RetainedRecords;

        // WHY: Keep the controlled cancellation point synchronous before observing or releasing the paused read and
        // its ownership state.
        // ReSharper disable once MethodHasAsyncOverload
        cancellation.Cancel();
        var failure = await Record.ExceptionAsync(async () => await operation);

        // Assert
        Assert.IsType<OperationCanceledException>(failure, exactMatch: false);
        Assert.Equal(3, heldDuringRead);
        Assert.Equal(0, source.LastExecution.RetainedRecords);
        Assert.Equal(1, source.DisposeCalls);
        Assert.Equal(0, source.LiveCursors);
    }

    [Fact]
    public async Task CanReachAsync_SuccessfulTerminal_AwaitsGenuinelySuspendedCursorDisposal()
    {
        // Arrange
        var entered = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var gate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var source = new GraphReadSourceFixture<int>(s_nodesZeroOne, new[] { new TestEdge<int>(1, 0, 1) })
        {
            DisposePause = async () =>
            {
                entered.SetResult(true);
                await gate.Task.WaitAsync(TestContext.Current.CancellationToken);
            },
        };

        var traversal = new GraphTraversal<string, int, int>(source);
        var options = new GraphQueryOptions { MaxRetainedSearchStates = 100 };

        // Act
        var operation = traversal.CanReachAsync(
            0,
            1,
            options: options,
            direction: GraphTraversalDirection.Forward,
            cancellationToken: TestContext.Current.CancellationToken);

        await entered.Task.WaitAsync(TestContext.Current.CancellationToken);
        var completedBeforeDispose = operation.IsCompleted;
        var liveDuringDispose = source.LiveCursors;
        gate.SetResult(true);
        var reachable = await operation;

        // Assert
        Assert.False(completedBeforeDispose);
        Assert.Equal(1, liveDuringDispose);
        Assert.True(reachable);
        Assert.Equal(0, source.LiveCursors);
        Assert.Equal(0, source.LastExecution!.RetainedRecords);
    }

    [Fact]
    public async Task CanReachAsync_SuspendedCleanupFault_RetainsItsIdentityAlongsideTheReadFault()
    {
        // Arrange
        var primary = new InvalidOperationException("read");
        var cleanup = new InvalidOperationException("dispose");
        var entered = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var gate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var source = new GraphReadSourceFixture<int>(s_nodesZeroOne, Array.Empty<TestEdge<int>>())
        {
            ReadFailure = primary,
            DisposeFailure = cleanup,
            DisposePause = async () =>
            {
                entered.SetResult(true);
                await gate.Task.WaitAsync(TestContext.Current.CancellationToken);
            },
        };

        var traversal = new GraphTraversal<string, int, int>(source);

        // Act
        var operation = traversal.CanReachAsync(
            0,
            1,
            direction: GraphTraversalDirection.Forward,
            options: null,
            cancellationToken: TestContext.Current.CancellationToken);

        await entered.Task.WaitAsync(TestContext.Current.CancellationToken);
        var pendingDuringDispose = !operation.IsCompleted;
        gate.SetResult(true);
        var failure = await Record.ExceptionAsync(async () => await operation);

        // Assert
        Assert.True(pendingDuringDispose);
        Assert.Collection(
            Assert.IsType<AggregateException>(failure)
                .InnerExceptions,
            value => Assert.Same(primary, value),
            value => Assert.Same(cleanup, value));

        Assert.Equal(0, source.LiveCursors);
    }

    [Fact]
    public async Task CanReachAsync_ElapsedTimeSpentDuringCleanup_CannotBecomeAnExactSuccessfulAnswer()
    {
        // Arrange
        var clock = new TraversalTestClock();
        var source = new GraphReadSourceFixture<int>(s_nodesZeroOne, new[] { new TestEdge<int>(1, 0, 1) })
        {
            OnDispose = () => clock.Advance(10),
        };

        var traversal = new GraphTraversal<string, int, int>(source, timeProvider: clock);
        var options = new GraphQueryOptions
        {
            MaxElapsedTime = TimeSpan.FromTicks(10),
            MaxRetainedSearchStates = 100,
        };

        // Act
        var failure = await Record.ExceptionAsync(async () =>
            await traversal.CanReachAsync(
                0,
                1,
                options: options,
                direction: GraphTraversalDirection.Forward,
                cancellationToken: TestContext.Current.CancellationToken));

        // Assert
        Assert.Equal(
            GraphBudgetKind.ElapsedTime,
            Assert.IsType<GraphBudgetExceededException>(failure)
                .Budget);

        Assert.Equal(0, source.LastExecution!.RetainedRecords);
    }

    [Fact]
    public async Task CanReachAsync_GenuineSuspended_OpenAndReadCompleteSequentiallyBeforeReturningAnAnswer()
    {
        // Arrange
        var openEntered = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var openGate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var readEntered = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var readGate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var source = new GraphReadSourceFixture<int>(s_nodesZeroOne, new[] { new TestEdge<int>(1, 0, 1) })
        {
            OpenPause = async cancellationToken =>
            {
                openEntered.SetResult(true);
                await openGate.Task.WaitAsync(cancellationToken);
            },
            ReadPause = async cancellationToken =>
            {
                readEntered.SetResult(true);
                await readGate.Task.WaitAsync(cancellationToken);
            },
        };

        var traversal = new GraphTraversal<string, int, int>(source);
        var options = new GraphQueryOptions { MaxRetainedSearchStates = 100 };

        // Act
        var operation = traversal.CanReachAsync(
            0,
            1,
            options: options,
            direction: GraphTraversalDirection.Forward,
            cancellationToken: TestContext.Current.CancellationToken);

        await openEntered.Task.WaitAsync(TestContext.Current.CancellationToken);
        var pendingDuringOpen = !operation.IsCompleted;
        var readersDuringOpen = source.ReadCalls;
        openGate.SetResult(true);
        await readEntered.Task.WaitAsync(TestContext.Current.CancellationToken);
        var pendingDuringRead = !operation.IsCompleted;
        readGate.SetResult(true);
        var reachable = await operation;

        // Assert
        Assert.True(pendingDuringOpen);
        Assert.Equal(0, readersDuringOpen);
        Assert.True(pendingDuringRead);
        Assert.True(reachable);
        Assert.Equal(0, source.LiveCursors);
        Assert.False(source.ReaderOpen);
        Assert.Equal(0, source.LastExecution!.RetainedRecords);
    }
}
