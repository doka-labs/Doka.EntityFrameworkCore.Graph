namespace Doka.Graph.Tests;

public sealed partial class GraphReadOwnershipTests
{
    [Fact]
    public async Task ExploreReachabilityAsync_ExploratoryTransition_StopIsUnknownRatherThanFalse()
    {
        // Arrange
        var source = GraphTraversalTests.Chain();
        var traversal = new GraphTraversal<string, int, int>(source);
        var options = new GraphQueryOptions
        {
            MaxExaminedTransitions = 0,
            MaxRetainedSearchStates = 100,
        };

        // Act
        var result = await traversal.ExploreReachabilityAsync(
            0,
            2,
            options: options,
            direction: GraphTraversalDirection.Forward,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Null(result.IsReachable);
        Assert.False(result.IsComplete);
        Assert.Equal(GraphStopReason.TransitionLimit, result.StopReason);
        Assert.Equal(0, source.LastExecution!.RetainedRecords);
        Assert.Equal(0, source.LiveCursors);
    }

    [Theory]
    [InlineData(GraphBudgetKind.ElapsedTime, 0)]
    [InlineData(GraphBudgetKind.ElapsedTime, 1)]
    [InlineData(GraphBudgetKind.ElapsedTime, 2)]
    [InlineData(GraphBudgetKind.ElapsedTime, 3)]
    [InlineData(GraphBudgetKind.ExaminedTransitions, 0)]
    [InlineData(GraphBudgetKind.ExaminedTransitions, 1)]
    [InlineData(GraphBudgetKind.ExaminedTransitions, 2)]
    [InlineData(GraphBudgetKind.ExaminedTransitions, 3)]
    [InlineData(GraphBudgetKind.RetainedSearchStates, 0)]
    [InlineData(GraphBudgetKind.RetainedSearchStates, 1)]
    [InlineData(GraphBudgetKind.RetainedSearchStates, 2)]
    [InlineData(GraphBudgetKind.RetainedSearchStates, 3)]
    public async Task
        ExploreReachabilityAsync_EarlierExecutionBudgetFailure_RemainsTheSameSourceErrorForEveryExploratoryTerminal(
            GraphBudgetKind dimension,
            int terminal
        )
    {
        // Arrange
        var captured = GraphExecutionScopeTests.CaptureActualBudgetFailure(dimension);
        var source = new GraphReadSourceFixture<int>([0, 1], [new TestEdge<int>(1, 0, 1)])
        {
            ReadFailure = captured.Failure,
        };

        var traversal = new GraphTraversal<string, int, int>(source);
        var options = new GraphQueryOptions { MaxRetainedSearchStates = 1000 };
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        var error = await Record.ExceptionAsync(async () =>
        {
            switch (terminal)
            {
                case 0:
                    await traversal.ExploreReachabilityAsync(
                        0,
                        1,
                        options: options,
                        direction: GraphTraversalDirection.Forward,
                        cancellationToken: cancellationToken);

                    break;

                case 1:
                    await traversal.ExploreReachableAsync(
                        0,
                        options: options,
                        direction: GraphTraversalDirection.Forward,
                        includeAnchor: false,
                        outputPredicate: null,
                        cancellationToken: cancellationToken);

                    break;

                case 2:
                    await traversal.ExploreFindPathAsync(
                        0,
                        1,
                        options: options,
                        direction: GraphTraversalDirection.Forward,
                        cancellationToken: cancellationToken);

                    break;

                case 3:
                    await traversal.ExploreShortestPathAsync(
                        0,
                        1,
                        options: options,
                        direction: GraphTraversalDirection.Forward,
                        cancellationToken: cancellationToken);

                    break;

                default:
                    throw new ArgumentOutOfRangeException(nameof(terminal));
            }
        });

        // Assert
        Assert.Same(captured.Failure, error);
        var execution = Assert.IsType<GraphExecutionScope>(source.LastExecution);
        Assert.NotSame(captured.Execution, execution);
        Assert.False(execution.IsOwnedBudgetFailure(captured.Failure));
        Assert.Equal(1, source.ReadCalls);
        Assert.Equal(1, source.DisposeCalls);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, source.LiveCursors);
        Assert.False(source.ReaderOpen);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExploreReachabilityAsync_CleanupBudgetException_IsNeverConvertedToExploratorySuccess(
        bool earlyPositive
    )
    {
        // Arrange
        var cleanup = new GraphBudgetExceededException(
            GraphBudgetKind.ExaminedTransitions,
            new GraphQueryOptions { MaxExaminedTransitions = 0 },
            "Independent cleanup budget marker.");

        var source = new GraphReadSourceFixture<int>(s_nodesZeroOneTwo, new[] { new TestEdge<int>(1, 0, 1) })
        {
            DisposeFailure = cleanup,
        };

        var traversal = new GraphTraversal<string, int, int>(source);
        var target = earlyPositive
            ? 1
            : 2;

        var options = new GraphQueryOptions { MaxRetainedSearchStates = 100 };

        // Act
        var failure = await Record.ExceptionAsync(async () =>
            await traversal.ExploreReachabilityAsync(
                0,
                target,
                options: options,
                direction: GraphTraversalDirection.Forward,
                cancellationToken: TestContext.Current.CancellationToken));

        // Assert
        Assert.Same(cleanup, failure);
        Assert.Equal(0, source.LastExecution!.RetainedRecords);
        Assert.Equal(0, source.LiveCursors);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExploreReachabilityAsync_CurrentExecutionBudgetFailureDuringCleanup_RemainsAnError(
        bool earlyPositive
    )
    {
        // Arrange
        GraphBudgetExceededException? cleanupFailure = null;
        GraphReadSourceFixture<int>? source = null;
        source = new GraphReadSourceFixture<int>([0, 1, 2], [new TestEdge<int>(1, 0, 1)])
        {
            OnDispose = () =>
            {
                // WHY: This deterministic probe intentionally observes live state changes during execution.
                // ReSharper disable once AccessToModifiedClosure
                var execution = source?.LastExecution
                    ?? throw new InvalidOperationException("The disposing cursor has no actual execution.");

                try
                {
                    execution.Retain(101);
                }
                catch (GraphBudgetExceededException denied)
                {
                    cleanupFailure = denied;
                }
            },

            // WHY: OnDispose precedes this fixture's release finally; propagate the error through DisposePause.
            DisposePause = () => ValueTask.FromException(
                cleanupFailure
                ?? throw new InvalidOperationException("The cleanup acquire unexpectedly succeeded.")),
        };

        var traversal = new GraphTraversal<string, int, int>(source);
        var options = new GraphQueryOptions { MaxRetainedSearchStates = 100 };
        var target = earlyPositive
            ? 1
            : 2;

        GraphReachabilityExploration? result = null;

        // Act
        var error = await Record.ExceptionAsync(async () =>
        {
            result = await traversal.ExploreReachabilityAsync(
                0,
                target,
                options: options,
                direction: GraphTraversalDirection.Forward,
                cancellationToken: TestContext.Current.CancellationToken);
        });

        // Assert
        var ownedFailure = Assert.IsType<GraphBudgetExceededException>(error);
        var execution = Assert.IsType<GraphExecutionScope>(source.LastExecution);
        Assert.Same(cleanupFailure, ownedFailure);
        Assert.True(execution.IsOwnedBudgetFailure(ownedFailure));
        Assert.Same(execution, ownedFailure.ExecutionOwner);
        Assert.Equal(GraphBudgetKind.RetainedSearchStates, ownedFailure.Budget);
        Assert.Null(result);
        Assert.Equal(1, source.ProjectedRows);
        Assert.Equal(1, source.DisposeCalls);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, source.LiveCursors);
        Assert.False(source.ReaderOpen);
    }

    [Fact]
    public async Task ExploreReachabilityAsync_CleanupFault_PreventsSuccessfulPartialAnswer()
    {
        // Arrange
        var cleanup = new InvalidOperationException("dispose");
        var source = new GraphReadSourceFixture<int>(s_nodesZeroOne, new[] { new TestEdge<int>(1, 0, 1) })
        {
            DisposeFailure = cleanup,
        };

        var traversal = new GraphTraversal<string, int, int>(source);
        var options = new GraphQueryOptions
        {
            MaxExaminedTransitions = 0,
            MaxRetainedSearchStates = 100,
        };

        // Act
        var failure = await Record.ExceptionAsync(async () =>
            await traversal.ExploreReachabilityAsync(
                0,
                1,
                options: options,
                direction: GraphTraversalDirection.Forward,
                cancellationToken: TestContext.Current.CancellationToken));

        // Assert
        var aggregate = Assert.IsType<AggregateException>(failure);
        Assert.IsType<GraphBudgetExceededException>(aggregate.InnerExceptions[0]);
        Assert.Same(cleanup, aggregate.InnerExceptions[1]);
        Assert.Equal(0, source.LastExecution!.RetainedRecords);
    }

    [Fact]
    public async Task ExploreReachabilityAsync_Cancellation_RemainsAnErrorInExploratoryMode()
    {
        // Arrange
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        await cancellation.CancelAsync();
        var source = GraphTraversalTests.Chain();
        var traversal = new GraphTraversal<string, int, int>(source);
        var options = new GraphQueryOptions { MaxElapsedTime = TimeSpan.Zero };

        // Act
        var failure = await Record.ExceptionAsync(async () =>
            await traversal.ExploreReachabilityAsync(
                0,
                2,
                options: options,
                direction: GraphTraversalDirection.Forward,
                cancellationToken: cancellation.Token));

        // Assert
        Assert.IsType<OperationCanceledException>(failure, exactMatch: false);
        Assert.Equal(0, source.InspectCalls);
        Assert.Equal(0, source.OpenCalls);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task ExploreReachabilityAsync_HostHardTransitionLimit_MakesAGenerousExploratoryCallExplicitlyUndecided(
        long hardLimit
    )
    {
        // Arrange
        var source = GraphTraversalTests.Chain();
        var traversal = new GraphTraversal<string, int, int>(
            source,
            hardLimits: new GraphQueryOptions { MaxExaminedTransitions = hardLimit });

        var call = new GraphQueryOptions { MaxExaminedTransitions = 100 };

        // Act
        var result = await traversal.ExploreReachabilityAsync(
            0,
            2,
            options: call,
            direction: GraphTraversalDirection.Forward,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.False(result.IsComplete);
        Assert.Null(result.IsReachable);
        Assert.Equal(GraphStopReason.TransitionLimit, result.StopReason);
        Assert.Equal(hardLimit, source.LastExecution!.ExaminedTransitions);
    }
}
