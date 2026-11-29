namespace Doka.Graph.Tests;

public sealed class GraphCostReadOwnershipTests
{
    [Fact]
    public void Improve_FailedMapReplacement_DoesNotLeakTheUnpublishedLabelReference()
    {
        // Arrange
        var marker = new InvalidOperationException("controlled publication failure");
        var comparer = new ThrowOnHashComparer(marker);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 1000 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var state = new GraphWeightedState<string, int, long, ExactInteger, GraphLongCostArithmetic>(
            execution,
            comparer);

        var source = state.Seed("A", true);
        var first = new GraphCostArc<string, int, long>(
            "B",
            1,
            EdgeKind.Directed,
            10,
            true,
            false,
            true,
            true,
            false);

        state.Improve(source, in first, ExactInteger.From(10), true);
        var replacement = new GraphCostArc<string, int, long>(
            "B",
            2,
            EdgeKind.Directed,
            1,
            true,
            false,
            true,
            true,
            false);

        Assert.True(state.TryCurrent("B", out var original));
        comparer.Arm(3);

        // Act
        // WHY: Record.Exception completes this callback before state is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var error = Record.Exception(() => state.Improve(source, in replacement, ExactInteger.From(1), true));
        var retained = execution.RetainedRecords;
        var current = state.Current["B"];
        var oldCost = state
            .Cost(current)
            .ToInt64();

        state.Dispose();

        // Assert
        Assert.Same(marker, error);
        Assert.Equal(original, current);
        Assert.Equal(10, oldCost);
        Assert.Equal(6, retained);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Fact]
    public void Dispose_FailedPartial_RoundCopyPreservesCompletedInputAndReleasesEveryActualMapOwner()
    {
        // Arrange
        var marker = new IOException("controlled partial round copy");
        var comparer = new ThrowOnHashComparer(marker);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 10 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var state = new GraphWeightedState<string, int, long, ExactInteger, GraphLongCostArithmetic>(
            execution,
            comparer);

        var source = state.Seed("A", false);
        state.BeginRound();
        var edge = new GraphCostArc<string, int, long>(
            "B",
            1,
            EdgeKind.Directed,
            10,
            true,
            false,
            true,
            true,
            false);

        var child = state.Improve(source, in edge, ExactInteger.From(10), false);
        state.CompleteRound();
        comparer.Arm(2);

        // Act
        var error = Record.Exception(state.BeginRound);
        var retained = execution.RetainedRecords;
        var inputCount = state.Current.Count;
        var completedChild = state.Current["B"];
        state.Dispose();

        // Assert
        Assert.Same(marker, error);
        Assert.Equal(5, retained);
        Assert.Equal(2, inputCount);
        Assert.Equal(child, completedChild);
        Assert.False(state.CleanupFailed);
        Assert.Equal(0, execution.RetainedRecords);
    }

    /// <summary>Stops a canceled read demand before dispatch when the operation has a separate token.</summary>
    [Fact]
    public async Task ReadAsync_CanceledDemand_DoesNotDispatchAnotherWeightedReadOrAbandonItsCursor()
    {
        // Arrange
        using var demand = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);

        // WHY: Demand cancellation must be observed even when the operation itself cannot be canceled.
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 8 },
            timeProvider: null,
            observations: null,
            cancellationToken: CancellationToken.None);

        var source = new GraphCostReadSourceFixture<int, long>(
            [0, 1],
            [new CostTestEdge<int, long>(1, 0, 1, 1)]);

        var expansion = new GraphCostExpansion<string, int, int, long>(execution);
        await expansion.OpenAsync(source, 0, GraphTraversalDirection.Forward, TestContext.Current.CancellationToken);

        // WHY: Keep the controlled cancellation point synchronous before observing or releasing the paused read and
        // its ownership state.
        // ReSharper disable once MethodHasAsyncOverload
        demand.Cancel();

        // Act
        var failure = await Record.ExceptionAsync(async () => await expansion.ReadAsync(demand.Token));
        var completed = await expansion.CloseAsync(failure);

        // Assert
        var canceled = Assert.IsType<OperationCanceledException>(completed, exactMatch: false);
        Assert.Equal(demand.Token, canceled.CancellationToken);
        Assert.False(execution.CancellationToken.CanBeCanceled);
        Assert.Equal(0, source.CostReadCalls);
        Assert.Equal(1, source.CostDisposeCalls);
        Assert.Equal(0, source.LiveCursors);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.False(expansion.CleanupFailed);
    }

    [Fact]
    public async Task ExploreMinimumCostAsync_QualificationCleanupBudgetFailure_CannotBecomeAnExploratoryStop()
    {
        // Arrange
        var marker = new GraphBudgetExceededException(
            GraphBudgetKind.RetainedSearchStates,
            new GraphQueryOptions { MaxRetainedSearchStates = 0 },
            "Independent cleanup budget marker.");

        var source = new GraphCostReadSourceFixture<int, long>(
            [0, 1],
            [new CostTestEdge<int, long>(1, 0, 1, 1)])
        {
            QualificationDisposeFailure = marker,
        };

        var traversal = GraphCostTraversal.ForLong(source);

        // Act
        var error = await Record.ExceptionAsync(async () =>
            await traversal.ExploreMinimumCostAsync(
                0,
                1,
                direction: GraphTraversalDirection.Forward,
                options: null,
                cancellationToken: TestContext.Current.CancellationToken));

        // Assert
        Assert.Same(marker, error);
        Assert.Equal(1, source.QualificationDisposeCalls);
        Assert.Equal(0, source.CostOpenCalls);
    }

    [Fact]
    public void Append_ProjectionCapacity_IsAcquiredBeforeAnInvalidCompleteRowCanBeConstructed()
    {
        // Arrange
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 1 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var batch = new GraphCostEdgeBatch<string, int, long>(execution, 1);

        // Act
        // WHY: Record.Exception completes this callback before batch is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var error = Record.Exception(() => batch.Append(null!, 1, EdgeKind.Directed, 1));
        batch.Dispose();

        // Assert
        Assert.IsType<GraphBudgetExceededException>(error);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Fact]
    public void Append_FailedProjectionConstruction_CompensatesItsReservationAndRejectsUseAfterDispose()
    {
        // Arrange
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 10 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var batch = new GraphCostEdgeBatch<string, int, long>(execution, 1);

        // Act
        // WHY: Record.Exception completes this callback before batch is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var error = Record.Exception(() => batch.Append(null!, 1, EdgeKind.Directed, 1));
        var afterFailure = execution.RetainedRecords;
        batch.Dispose();
        var afterDispose = Record.Exception(() => _ = batch.Count);

        // Assert
        Assert.IsType<ArgumentNullException>(error);
        Assert.Equal(1, afterFailure);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.IsType<ObjectDisposedException>(afterDispose);
    }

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

    [Fact]
    public async Task ExploreMinimumCostAsync_NativeReadAnd_DisposeFailuresBothRetainTheirOriginalObjects()
    {
        // Arrange
        var read = new InvalidOperationException("controlled weighted read");
        var cleanup = new IOException("controlled weighted dispose");
        var source = new GraphCostReadSourceFixture<int, long>(
            [0, 1],
            [new CostTestEdge<int, long>(1, 0, 1, 1)])
        {
            ReadFailure = read,
            DisposeFailure = cleanup,
        };

        // Act
        var error = await Record.ExceptionAsync(async () =>
            await GraphCostTraversal
                .ForLong(source)
                .ExploreMinimumCostAsync(
                    0,
                    1,
                    options: new GraphQueryOptions { MaxRetainedSearchStates = 1000 },
                    direction: GraphTraversalDirection.Forward,
                    cancellationToken: TestContext.Current.CancellationToken));

        // Assert
        var aggregate = Assert
            .IsType<AggregateException>(error)
            .Flatten();

        Assert.Contains(read, aggregate.InnerExceptions);
        Assert.Contains(cleanup, aggregate.InnerExceptions);
        Assert.Equal(0, source.LastExecution!.RetainedRecords);
        Assert.Equal(0, source.LiveCursors);
    }

    [Theory]
    [InlineData(GraphBudgetKind.ElapsedTime, false)]
    [InlineData(GraphBudgetKind.ElapsedTime, true)]
    [InlineData(GraphBudgetKind.ExaminedTransitions, false)]
    [InlineData(GraphBudgetKind.ExaminedTransitions, true)]
    [InlineData(GraphBudgetKind.RetainedSearchStates, false)]
    [InlineData(GraphBudgetKind.RetainedSearchStates, true)]
    public async Task ExploreMinimumSignedCostAsync_EarlierExecutionBudgetFailure_CannotBecomeAnExploratoryCostStop(
        GraphBudgetKind dimension,
        bool allowNegative
    )
    {
        // Arrange
        var captured = GraphExecutionScopeTests.CaptureActualBudgetFailure(dimension);
        var source = new GraphCostReadSourceFixture<int, long>(
            [0, 1],
            [new CostTestEdge<int, long>(1, 0, 1, 1)])
        {
            ReadFailure = captured.Failure,
        };

        var traversal = GraphCostTraversal.ForLong(source);
        var options = new GraphQueryOptions { MaxRetainedSearchStates = 1000 };
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        var error = await Record.ExceptionAsync(async () =>
        {
            if (allowNegative)
            {
                await traversal.ExploreMinimumSignedCostAsync(
                    0,
                    1,
                    options: options,
                    direction: GraphTraversalDirection.Forward,
                    cancellationToken: cancellationToken);
            }
            else
            {
                await traversal.ExploreMinimumCostAsync(
                    0,
                    1,
                    options: options,
                    direction: GraphTraversalDirection.Forward,
                    cancellationToken: cancellationToken);
            }
        });

        // Assert
        Assert.Same(captured.Failure, error);
        var execution = Assert.IsType<GraphExecutionScope>(source.LastExecution);
        Assert.NotSame(captured.Execution, execution);
        Assert.False(execution.IsOwnedBudgetFailure(captured.Failure));
        Assert.Equal(1, source.CostReadCalls);
        Assert.Equal(1, source.CostDisposeCalls);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, source.LiveCursors);
        Assert.False(source.ReaderOpen);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExploreMinimumSignedCostAsync_CleanupBudgetFailureAtEofOrEarlyCycleProof_RemainsAnError(
        bool earlyCycle
    )
    {
        // Arrange
        var marker = new GraphBudgetExceededException(
            GraphBudgetKind.RetainedSearchStates,
            new GraphQueryOptions { MaxRetainedSearchStates = 0 },
            "Independent cleanup budget marker.");

        var source = new GraphCostReadSourceFixture<int, long>(
            [0, 1],
            earlyCycle
                ? [new CostTestEdge<int, long>(1, 0, 0, -1)]
                : [])
        {
            DisposeFailure = marker,
        };

        var traversal = GraphCostTraversal.ForLong(source);

        // Act
        var error = await Record.ExceptionAsync(async () =>
        {
            if (earlyCycle)
            {
                await traversal.ExploreMinimumSignedCostAsync(
                    0,
                    0,
                    direction: GraphTraversalDirection.Forward,
                    options: null,
                    cancellationToken: TestContext.Current.CancellationToken);
            }
            else
            {
                await traversal.ExploreMinimumCostAsync(
                    0,
                    1,
                    direction: GraphTraversalDirection.Forward,
                    options: null,
                    cancellationToken: TestContext.Current.CancellationToken);
            }
        });

        // Assert
        Assert.Same(marker, error);
        Assert.Equal(0, source.LiveCursors);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExploreMinimumSignedCostAsync_CurrentExecutionBudgetFailureDuringWeightedCleanup_RemainsAnError(
        bool allowNegative
    )
    {
        // Arrange
        GraphBudgetExceededException? cleanupFailure = null;
        var source = new GraphCostReadSourceFixture<int, long>(
            [0, 1],
            [new CostTestEdge<int, long>(1, 0, 1, 1)])
        {
            OnDispose = execution =>
            {
                try
                {
                    execution.Retain(1001);
                }
                catch (GraphBudgetExceededException denied)
                {
                    cleanupFailure = denied;

                    throw;
                }
            },
        };

        var traversal = GraphCostTraversal.ForLong(source);
        var options = new GraphQueryOptions { MaxRetainedSearchStates = 1000 };
        object? result = null;

        // Act
        var error = await Record.ExceptionAsync(async () =>
        {
            if (allowNegative)
            {
                result = await traversal.ExploreMinimumSignedCostAsync(
                    0,
                    1,
                    options: options,
                    direction: GraphTraversalDirection.Forward,
                    cancellationToken: TestContext.Current.CancellationToken);
            }
            else
            {
                result = await traversal.ExploreMinimumCostAsync(
                    0,
                    1,
                    options: options,
                    direction: GraphTraversalDirection.Forward,
                    cancellationToken: TestContext.Current.CancellationToken);
            }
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
        Assert.Equal(1, source.CostDisposeCalls);
        Assert.Equal(0, execution.RetainedRecords);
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
    public async Task ExploreMinimumCostAsync_QualificationAndSearch_ShareOneElapsedClock()
    {
        // Arrange
        var clock = new WeightedTestClock();
        var source = new GraphCostReadSourceFixture<int, long>(
            [0, 1],
            [new CostTestEdge<int, long>(1, 0, 1, 1)])
        {
            BeforeQualification = _ => clock.Advance(6),
            BeforeRead = _ => clock.Advance(5),
        };

        var traversal = GraphCostTraversal.ForLong(source, timeProvider: clock);

        // Act
        var result = await traversal.ExploreMinimumCostAsync(
            0,
            1,
            options: new GraphQueryOptions
            {
                MaxElapsedTime = TimeSpan.FromTicks(10),
                MaxRetainedSearchStates = 1000,
            },
            direction: GraphTraversalDirection.Forward,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.False(result.IsComplete);
        Assert.Null(result.Candidate);
        Assert.Null(result.ProvenResult);
        Assert.Equal(GraphStopReason.ElapsedTimeLimit, result.StopReason);
        Assert.Equal(0, source.LastExecution!.RetainedRecords);
    }

    [Fact]
    public async Task
        ExploreMinimumCostAsync_ReconstructionFailureAfterOutputReservation_ReleasesTheUnpublishedWitness()
    {
        // Arrange
        GraphCostReadSourceFixture<int, long>? source = null;
        var armed = false;
        var observed = false;
        var clock = new WeightedTestClock
        {
            Observe = () =>
            {
                // WHY: This one-edge fixture retains nine search/read records before reconstruction.
                // The tenth is the reserved output step, before any candidate can be completed.
                // WHY: This deterministic probe intentionally observes live state changes during execution.
                // ReSharper disable once AccessToModifiedClosure
                observed |= armed && source?.LastExecution?.RetainedRecords == 10;

                return observed
                    ? 10
                    : 0;
            },
        };

        source = new GraphCostReadSourceFixture<int, long>(
            [0, 1],
            [new CostTestEdge<int, long>(1, 0, 1, 1)])
        {
            BeforeRead = _ => armed = true,
        };

        // Act
        var result = await GraphCostTraversal
            .ForLong(source, timeProvider: clock)
            .ExploreMinimumCostAsync(
                0,
                1,
                options: new GraphQueryOptions
                {
                    MaxElapsedTime = TimeSpan.FromTicks(10),
                    MaxRetainedSearchStates = 1000,
                },
                direction: GraphTraversalDirection.Forward,
                cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.True(observed);
        Assert.False(result.IsComplete);
        Assert.Null(result.Candidate);
        Assert.Null(result.ProvenResult);
        Assert.Equal(GraphStopReason.ElapsedTimeLimit, result.StopReason);
        Assert.Equal(0, source.LastExecution!.RetainedRecords);
    }

    [Fact]
    public async Task ExploreMinimumCostAsync_AccountingInvariantFaults_DoNotMaskNativeFailuresOrSkipOtherOwners()
    {
        // Arrange
        var read = new InvalidOperationException("controlled read");
        var cleanup = new IOException("controlled native cleanup");
        var source = new GraphCostReadSourceFixture<int, long>(
            [0, 1],
            [new CostTestEdge<int, long>(1, 0, 1, 1)])
        {
            ReadFailure = read,
            DisposeFailure = cleanup,
            OnDispose = execution => execution.Release(execution.RetainedRecords!.Value),
        };

        // Act
        var error = await Record.ExceptionAsync(async () =>
            await GraphCostTraversal
                .ForLong(source)
                .ExploreMinimumCostAsync(
                    0,
                    1,
                    options: new GraphQueryOptions { MaxRetainedSearchStates = 1000 },
                    direction: GraphTraversalDirection.Forward,
                    cancellationToken: TestContext.Current.CancellationToken));

        // Assert
        var failures = Assert
            .IsType<AggregateException>(error)
            .Flatten()
            .InnerExceptions;

        Assert.Contains(read, failures);
        Assert.Contains(cleanup, failures);
        Assert.True(failures.Count >= 3);
        Assert.Equal(0, source.LiveCursors);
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

    [Fact]
    public void Create_AChildWitness_RetainsTheOldParentVersionAfterTheCurrentParentWasReplaced()
    {
        // Arrange
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 1000 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var state = new GraphWeightedState<int, int, long, ExactInteger, GraphLongCostArithmetic>(
            execution,
            EqualityComparer<int>.Default);

        var start = state.Seed(0, false);
        state.BeginRound();
        var oldParentEdge = new GraphCostArc<int, int, long>(
            1,
            1,
            EdgeKind.Directed,
            10,
            true,
            false,
            true,
            true,
            false);

        var otherEdge = new GraphCostArc<int, int, long>(
            2,
            2,
            EdgeKind.Directed,
            0,
            true,
            false,
            true,
            true,
            false);

        var oldParent = state.Improve(start, in oldParentEdge, ExactInteger.From(10), false);
        var other = state.Improve(start, in otherEdge, ExactInteger.From(0), false);
        state.CompleteRound();
        state.BeginRound();
        var childEdge = new GraphCostArc<int, int, long>(
            3,
            3,
            EdgeKind.Directed,
            1,
            true,
            false,
            true,
            true,
            false);

        var replacementEdge = new GraphCostArc<int, int, long>(
            1,
            4,
            EdgeKind.Directed,
            1,
            true,
            false,
            true,
            true,
            false);

        var child = state.Improve(oldParent, in childEdge, ExactInteger.From(1), false);
        var replacement = state.Improve(other, in replacementEdge, ExactInteger.From(1), false);
        state.CompleteRound();
        var oldPathCost = state
            .Cost(child)
            .ToInt64();

        var currentParentCost = state
            .Cost(replacement)
            .ToInt64();

        // Act
        var path = GraphPathReconstruction.Create(new GraphReference<string>("fixture"), state, child, execution);
        state.Dispose();
        execution.Release(path.Count);

        // Assert
        Assert.Equal(11, oldPathCost);
        Assert.Equal(1, currentParentCost);
        Assert.Equal(2, path.Count);
        Assert.Equal(1, path[0].Edge.Key);
        Assert.Equal(3, path[1].Edge.Key);
        Assert.Equal(0, path.Start.Key);
        Assert.Equal(3, path.End.Key);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Theory]
    [InlineData(false, 0)]
    [InlineData(false, 1)]
    [InlineData(false, 8)]
    [InlineData(true, 0)]
    [InlineData(true, 1)]
    [InlineData(true, 8)]
    public async Task MinimumSignedCostAsync_ActualRetainedAcquisitionExhaustion_ThrowsAndCleansForExactCostQueries(
        bool allowNegative,
        long limit
    )
    {
        // Arrange
        var source = new GraphCostReadSourceFixture<int, long>(
            [0, 1],
            [new CostTestEdge<int, long>(1, 0, 1, 1)]);

        var traversal = GraphCostTraversal.ForLong(source);
        var options = new GraphQueryOptions { MaxRetainedSearchStates = limit };

        // Act
        var error = await Record.ExceptionAsync(async () =>
        {
            if (allowNegative)
            {
                await traversal.MinimumSignedCostAsync(
                    0,
                    1,
                    options: options,
                    direction: GraphTraversalDirection.Forward,
                    cancellationToken: TestContext.Current.CancellationToken);
            }
            else
            {
                await traversal.MinimumCostAsync(
                    0,
                    1,
                    options: options,
                    direction: GraphTraversalDirection.Forward,
                    cancellationToken: TestContext.Current.CancellationToken);
            }
        });

        // Assert
        var budget = Assert.IsType<GraphBudgetExceededException>(error);
        Assert.Equal(GraphBudgetKind.RetainedSearchStates, budget.Budget);
        Assert.Equal(0, source.LastExecution!.RetainedRecords);
        Assert.Equal(0, source.LiveCursors);
        Assert.False(source.ReaderOpen);
    }

    [Theory]
    [InlineData(false, 0)]
    [InlineData(false, 1)]
    [InlineData(false, 8)]
    [InlineData(true, 0)]
    [InlineData(true, 1)]
    [InlineData(true, 8)]
    public async Task
        ExploreMinimumSignedCostAsync_ActualRetainedAcquisitionExhaustion_RemainsUnknownForExploratoryCostQueries(
            bool allowNegative,
            long limit
        )
    {
        // Arrange
        var source = new GraphCostReadSourceFixture<int, long>(
            [0, 1],
            [new CostTestEdge<int, long>(1, 0, 1, 1)]);

        var traversal = GraphCostTraversal.ForLong(source);
        var options = new GraphQueryOptions { MaxRetainedSearchStates = limit };
        bool complete;
        bool hasCandidate;
        bool hasProof;
        GraphStopReason stopReason;

        // Act
        if (allowNegative)
        {
            var result = await traversal.ExploreMinimumSignedCostAsync(
                0,
                1,
                options: options,
                direction: GraphTraversalDirection.Forward,
                cancellationToken: TestContext.Current.CancellationToken);

            complete = result.IsComplete;
            hasCandidate = result.Candidate is not null;
            hasProof = result.ProvenResult is not null;
            stopReason = result.StopReason;
        }
        else
        {
            var result = await traversal.ExploreMinimumCostAsync(
                0,
                1,
                options: options,
                direction: GraphTraversalDirection.Forward,
                cancellationToken: TestContext.Current.CancellationToken);

            complete = result.IsComplete;
            hasCandidate = result.Candidate is not null;
            hasProof = result.ProvenResult is not null;
            stopReason = result.StopReason;
        }

        // Assert
        Assert.False(complete);
        Assert.False(hasCandidate);
        Assert.False(hasProof);
        Assert.Equal(GraphStopReason.RetainedStateLimit, stopReason);
        Assert.Equal(0, source.LastExecution!.RetainedRecords);
        Assert.Equal(0, source.LiveCursors);
        Assert.False(source.ReaderOpen);
    }

    [Fact]
    public async Task ExploreMinimumSignedCostAsync_ProvisionalOutput_UsesTheNonthrowingArithmeticPolicyConsumer()
    {
        // Arrange
        var source = new GraphCostReadSourceFixture<int, long>(
            [0, 1, 2, 3],
            [
                new CostTestEdge<int, long>(1, 0, 1, long.MaxValue),
                new CostTestEdge<int, long>(2, 0, 2, 0),
                new CostTestEdge<int, long>(3, 1, 3, 1),
                new CostTestEdge<int, long>(4, 2, 3, 0),
            ]);

        var traversal = new GraphCostTraversal<string, int, int, long, ExactInteger, ProvisionalProjectionProbe>(
            source);

        // Act
        var result = await traversal.ExploreMinimumSignedCostAsync(
            0,
            3,
            direction: GraphTraversalDirection.Forward,
            options: null,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.True(result.IsComplete);
        Assert.Equal(GraphSignedCostOutcome.Found, result.ProvenResult!.Outcome);
        Assert.Equal(0, result.ProvenResult.Path!.Cost);
        Assert.Equal(2, result.ProvenResult.Path.Count);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Admit_SharedArcExamination_ChargesRejectedTransitionsExactlyOnce(
        bool sourceCharged
    )
    {
        // Arrange
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxExaminedTransitions = 1 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var arc = new GraphArc<int, int>(
            1,
            7,
            EdgeKind.Directed,
            false,
            false,
            true,
            sourceCharged);

        if (sourceCharged)
        {
            execution.AcquireTransition();
        }

        // Act
        var admitted = GraphArcRules.Admit(
            new GraphRules(GraphKind.Directed),
            EqualityComparer<int>.Default,
            0,
            GraphTraversalDirection.Forward,
            in arc,
            execution);

        // Assert
        Assert.False(admitted);
        Assert.Equal(1, execution.ExaminedTransitions);
    }

    [Fact]
    public void Admit_SharedArcExamination_ValidatesProjectionOrientationEvenWhenAdmissionWouldReject()
    {
        // Arrange
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxExaminedTransitions = 1 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var arc = new GraphArc<int, int>(
            1,
            7,
            EdgeKind.Directed,
            true,
            false,
            true,
            false);

        // Act
        var error = Record.Exception(() => GraphArcRules.Admit(
            new GraphRules(GraphKind.Directed),
            EqualityComparer<int>.Default,
            0,
            GraphTraversalDirection.Forward,
            in arc,
            execution));

        // Assert
        Assert.IsType<InvalidOperationException>(error);
        Assert.Equal(1, execution.ExaminedTransitions);
    }

    private readonly struct ProvisionalProjectionProbe : IGraphCostArithmetic<long, ExactInteger>
    {
        public static ExactInteger Zero => default;

        public static ExactInteger Import(
            long value
        ) => ExactInteger.From(value);

        public static ExactInteger Add(
            ExactInteger left,
            ExactInteger right
        ) => left.Add(right);

        public static ExactInteger Subtract(
            ExactInteger left,
            ExactInteger right
        ) => left.Subtract(right);

        public static int Compare(
            ExactInteger left,
            ExactInteger right
        ) => left.CompareTo(right);

        public static bool TryProject(
            ExactInteger exact,
            out long value
        ) => exact.TryToInt64(out value);

        public static long Project(
            ExactInteger exact
        ) => exact.TryToInt64(out var value)
            ? value
            : throw new ProvisionalProjectionSentinel();
    }

    private sealed class ProvisionalProjectionSentinel : InvalidOperationException;

    private sealed class WeightedTestClock : TimeProvider
    {
        private long _ticks;

        internal Func<long>? Observe { get; init; }

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => Observe?.Invoke() ?? _ticks;

        internal void Advance(
            long ticks
        ) => _ticks += ticks;
    }

    private sealed class ThrowOnHashComparer : IEqualityComparer<string>
    {
        private readonly Exception _failure;

        private int _calls;
        private int _throwAt = -1;

        public ThrowOnHashComparer(
            Exception failure
        )
        {
            _failure = failure;
        }

        public bool Equals(
            string? left,
            string? right
        ) => StringComparer.Ordinal.Equals(left, right);

        public int GetHashCode(
            string value
        )
        {
            _calls++;

            if (_calls == _throwAt)
            {
                _throwAt = -1;

                throw _failure;
            }

            return StringComparer.Ordinal.GetHashCode(value);
        }

        internal void Arm(
            int relativeCall
        ) => _throwAt = _calls + relativeCall;
    }
}
