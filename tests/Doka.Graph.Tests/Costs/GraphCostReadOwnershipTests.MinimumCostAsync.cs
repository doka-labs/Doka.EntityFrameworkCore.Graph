namespace Doka.Graph.Tests;

public sealed partial class GraphCostReadOwnershipTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MinimumCostAsync_SourceAndConsumerCharging_PreserveExactWorkAndRetainedEqualityAtEof(
        bool sourceCharges
    )
    {
        // Arrange
        var source = new GraphCostReadSourceFixture<int, long>(
            [0, 1],
            [new CostTestEdge<int, long>(1, 0, 1, 1)])
        {
            BatchSize = 1,
            ChargeInSource = sourceCharges,
        };

        var options = new GraphQueryOptions
        {
            MaxExaminedTransitions = 2,
            MaxRetainedSearchStates = 9,
        };

        // Act
        var result = await GraphCostTraversal
            .ForLong(source)
            .MinimumCostAsync(
                0,
                1,
                options: options,
                direction: GraphTraversalDirection.Forward,
                cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(1, result.Path!.Cost);
        Assert.Equal(2, source.LastExecution!.ExaminedTransitions);
        Assert.Equal(0, source.LastExecution.RetainedRecords);
        Assert.Equal(1, source.ProjectedRows);
        Assert.Equal(1, source.LargestBatch);
        Assert.Equal(1, source.CostDisposeCalls);
        Assert.Equal(0, source.LiveCursors);
        Assert.False(source.ReaderOpen);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MinimumCostAsync_TrulySuspended_OpenOrReadHonorsCancellationAndReleasesAllOwnedRecords(
        bool pauseRead
    )
    {
        // Arrange
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var neverReleased = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(
            TestContext.Current.CancellationToken);

        async ValueTask Pause(
            CancellationToken cancellationToken
        )
        {
            entered.TrySetResult();
            await neverReleased.Task.WaitAsync(cancellationToken);
        }

        var source = new GraphCostReadSourceFixture<int, long>(
            [0, 1],
            [new CostTestEdge<int, long>(1, 0, 1, 1)])
        {
            OpenPause = pauseRead
                ? null
                : Pause,
            ReadPause = pauseRead
                ? Pause
                : null,
        };

        var traversal = GraphCostTraversal.ForLong(source);

        // Act
        var pending = traversal
            .MinimumCostAsync(
                0,
                1,
                options: new GraphQueryOptions { MaxRetainedSearchStates = 1000 },
                direction: GraphTraversalDirection.Forward,
                cancellationToken: cancellation.Token)
            .AsTask();

        await entered.Task.WaitAsync(TestContext.Current.CancellationToken);

        // WHY: Keep the controlled cancellation point synchronous before observing or releasing the paused read and
        // its ownership state.
        // ReSharper disable once MethodHasAsyncOverload
        cancellation.Cancel();
        var error = await Record.ExceptionAsync(async () => await pending);

        // Assert
        var canceled = Assert.IsType<OperationCanceledException>(error, exactMatch: false);
        Assert.Equal(cancellation.Token, canceled.CancellationToken);
        Assert.Equal(0, source.LastExecution!.RetainedRecords);
        Assert.Equal(0, source.LiveCursors);
        Assert.Equal(
            pauseRead
                ? 1
                : 0,
            source.CostDisposeCalls);
    }

    [Fact]
    public async Task MinimumCostAsync_AResult_DoesNotReturnBeforeItsSuspendedCursorDisposalCompletes()
    {
        // Arrange
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var source = new GraphCostReadSourceFixture<int, long>(
            [0, 1],
            [new CostTestEdge<int, long>(1, 0, 1, 1)])
        {
            DisposePause = async () =>
            {
                entered.TrySetResult();
                await release.Task;
            },
        };

        // Act
        var pending = GraphCostTraversal
            .ForLong(source)
            .MinimumCostAsync(
                0,
                1,
                direction: GraphTraversalDirection.Forward,
                options: null,
                cancellationToken: TestContext.Current.CancellationToken)
            .AsTask();

        await entered.Task.WaitAsync(TestContext.Current.CancellationToken);
        var completedBeforeDisposal = pending.IsCompleted;
        release.TrySetResult();
        var result = await pending;

        // Assert
        Assert.False(completedBeforeDisposal);
        Assert.Equal(1, result.Path!.Cost);
        Assert.Equal(0, source.LiveCursors);
    }

    [Fact]
    public async Task MinimumCostAsync_WeightedReads_WaitForTheActualQualificationResourceToFinishDisposing()
    {
        // Arrange
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var source = new GraphCostReadSourceFixture<int, long>(
            [0, 1],
            [new CostTestEdge<int, long>(1, 0, 1, 1)])
        {
            QualificationDisposePause = async () =>
            {
                entered.TrySetResult();
                await release.Task;
            },
        };

        // Act
        var pending = GraphCostTraversal
            .ForLong(source)
            .MinimumCostAsync(
                0,
                1,
                direction: GraphTraversalDirection.Forward,
                options: null,
                cancellationToken: TestContext.Current.CancellationToken)
            .AsTask();

        await entered.Task.WaitAsync(TestContext.Current.CancellationToken);
        var opensBeforeDisposal = source.CostOpenCalls;
        var completedBeforeDisposal = pending.IsCompleted;
        release.TrySetResult();
        var result = await pending;

        // Assert
        Assert.False(completedBeforeDisposal);
        Assert.Equal(0, opensBeforeDisposal);
        Assert.Equal(1, source.QualificationDisposeCalls);
        Assert.Equal(1, result.Path!.Cost);
    }

    [Fact]
    public async Task MinimumCostAsync_EarlierCostPath_RemainsStableAfterBuffersClearAndAnotherQueryRuns()
    {
        // Arrange
        var source = new GraphCostReadSourceFixture<int, long>(
            [0, 1, 2],
            [
                new CostTestEdge<int, long>(7, 0, 1, 2),
                new CostTestEdge<int, long>(8, 1, 2, 3),
            ]);

        var traversal = GraphCostTraversal.ForLong(source);

        // Act
        var first = await traversal.MinimumCostAsync(
            0,
            2,
            direction: GraphTraversalDirection.Forward,
            options: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var second = await traversal.MinimumCostAsync(
            1,
            2,
            direction: GraphTraversalDirection.Forward,
            options: null,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(5, first.Path!.Cost);
        Assert.Equal(2, first.Path.Count);
        Assert.Equal(7, first.Path.Path[0].Edge.Key);
        Assert.Equal(8, first.Path.Path[1].Edge.Key);
        Assert.Equal(0, first.Path.Path.Start.Key);
        Assert.Equal(3, second.Path!.Cost);
        Assert.Equal(1, second.Path.Count);
    }
}
