namespace Doka.Graph.Tests;

/// <summary>Checks acquisition, cleanup, async suspension and exploratory proof boundaries adversarially.</summary>
public sealed class GraphReadOwnershipTests
{
    // WHY: These literal inputs are only read or copied; sharing avoids per-case array allocations.
    private static readonly int[] s_nodesZeroOne = [0, 1];
    private static readonly int[] s_nodesZeroOneTwo = [0, 1, 2];

    [Fact]
    public async Task ARealAwaitedProducerExposesInputOutputOverlapEvenAfterItsInputBatchWasDisposed()
    {
        // Arrange
        var observations = new GraphExecutionObservations();
        var scope = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 6 },
            observations: observations,
            timeProvider: null,
            cancellationToken: TestContext.Current.CancellationToken);

        // Act
        var output = await CopyObservedBatchAsync(scope, TestContext.Current.CancellationToken);
        var returned = observations.Capture();
        var first = output[0].EdgeKey;
        var second = output[1].EdgeKey;
        var count = output.Count;
        output.Dispose();
        var final = observations.Capture();

        // Assert
        Assert.Equal(2, count);
        Assert.Equal(11, first);
        Assert.Equal(12, second);
        GraphExecutionObservationsTests.AssertLedger(returned, 3, 6);
        Assert.Equal(
            2,
            returned.Role(GraphRetainedRole.ProjectionBatch)
                .AtGlobalPeak);

        Assert.Equal(
            4,
            returned.Role(GraphRetainedRole.ProjectionRow)
                .AtGlobalPeak);

        Assert.Equal(
            4,
            returned.Capacity(GraphObservationStorage.ProjectionSlots)
                .Current);

        Assert.Equal(
            6,
            returned.Capacity(GraphObservationStorage.ProjectionSlots)
                .Peak);

        GraphExecutionObservationsTests.AssertLedger(final, 0, 6);
        Assert.Equal(4, final.Work(GraphObservationMetric.ProjectionRowsCopied));
        Assert.Equal(4, final.Work(GraphObservationMetric.ProjectionRowsCommitted));
        Assert.Equal(4, final.Work(GraphObservationMetric.ProjectionRowsCleared));
        Assert.Equal(6, final.Work(GraphObservationMetric.ProjectionSlotsCleared));
        Assert.Equal(2, final.Work(GraphObservationMetric.BatchCleanups));
        Assert.Equal(
            0,
            final.Capacity(GraphObservationStorage.ProjectionSlots)
                .Current);

        Assert.Equal(
            0,
            final.Role(GraphRetainedRole.Unclassified)
                .Acquired);

        Assert.Equal(6, scope.PeakRetainedRecords);
        Assert.Equal(0, scope.RetainedRecords);
    }

    [Fact]
    public void ActualFailedProjectionCompensatesItsPendingRoleExactlyOnceWithoutACommittedRow()
    {
        // Arrange
        var observations = new GraphExecutionObservations();
        var scope = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 2 },
            observations: observations,
            timeProvider: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var batch = new GraphEdgeBatch<string, int>(scope, 4);

        // Act
        // WHY: Record.Exception completes this callback before batch is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var error = Record.Exception(() => batch.Append(null!, 1, EdgeKind.Directed));
        var compensated = observations.Capture();
        batch.Dispose();
        var final = observations.Capture();

        // Assert
        Assert.IsType<ArgumentNullException>(error);
        GraphExecutionObservationsTests.AssertLedger(compensated, 1, 2);
        Assert.Equal(
            1,
            compensated.Role(GraphRetainedRole.ProjectionRow)
                .Acquired);

        Assert.Equal(
            1,
            compensated.Role(GraphRetainedRole.ProjectionRow)
                .Released);

        Assert.Equal(1, compensated.Work(GraphObservationMetric.Compensations));
        Assert.Equal(0, compensated.Work(GraphObservationMetric.ProjectionRowsCommitted));
        GraphExecutionObservationsTests.AssertLedger(final, 0, 2);
        Assert.Equal(
            1,
            final.Role(GraphRetainedRole.ProjectionRow)
                .Released);

        Assert.Equal(4, final.Work(GraphObservationMetric.ProjectionSlotsCleared));
        Assert.Equal(0, final.Work(GraphObservationMetric.ProjectionRowsCleared));
        Assert.Equal(0, scope.RetainedRecords);
    }

    private static async ValueTask<GraphEdgeBatch<int, int>> CopyObservedBatchAsync(
        GraphExecutionScope scope,
        CancellationToken cancellationToken
    )
    {
        await Task.Yield();
        cancellationToken.ThrowIfCancellationRequested();
        using var input = new GraphEdgeBatch<int, int>(scope, 2);
        input.Append(1, 11, EdgeKind.Directed);
        input.Append(2, 12, EdgeKind.Directed);
        var output = new GraphEdgeBatch<int, int>(scope, 4);

        try
        {
            CopyObservedRows(input, output);

            return output;
        }
        catch (Exception primary)
        {
            GraphReadCleanup.Throw(GraphReadCleanup.Capture(output, primary));

            throw;
        }
    }

    private static void CopyObservedRows(
        GraphEdgeBatch<int, int> input,
        GraphEdgeBatch<int, int> output
    )
    {
        for (var index = 0; index < input.Count; index++)
        {
            ref readonly var row = ref input[index];
            output.Append(
                row.Neighbor,
                row.EdgeKey,
                row.Kind,
                row.IsReversed,
                row.IsNodeAdmitted,
                row.IsEdgeAdmitted,
                row.ExaminationAlreadyCharged);
        }
    }

    [Fact]
    public void BatchReservesBeforeConstructingAnInvalidProjection()
    {
        // Arrange
        var scope = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 1 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var batch = new GraphEdgeBatch<string, int>(scope, 1);

        // Act
        // WHY: Record.Exception completes this callback before batch is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var failure = Record.Exception(() => batch.Append(null!, 1, EdgeKind.Directed));
        var retainedBeforeDispose = scope.RetainedRecords;
        var countBeforeDispose = batch.Count;
        batch.Dispose();

        // Assert
        Assert.Equal(
            GraphBudgetKind.RetainedSearchStates,
            Assert.IsType<GraphBudgetExceededException>(failure)
                .Budget);

        Assert.Equal(1, retainedBeforeDispose);
        Assert.Equal(0, countBeforeDispose);
        Assert.Equal(0, scope.RetainedRecords);
    }

    [Fact]
    public void FailedProjectionConstructionReturnsItsReservation()
    {
        // Arrange
        var scope = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 2 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var batch = new GraphEdgeBatch<string, int>(scope, 1);

        // Act
        // WHY: Record.Exception completes this callback before batch is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var failure = Record.Exception(() => batch.Append(null!, 1, EdgeKind.Directed));
        var retainedBeforeDispose = scope.RetainedRecords;
        var countBeforeDispose = batch.Count;
        batch.Dispose();

        // Assert
        Assert.IsType<ArgumentNullException>(failure);
        Assert.Equal(1, retainedBeforeDispose);
        Assert.Equal(0, countBeforeDispose);
        Assert.Equal(0, scope.RetainedRecords);
    }

    [Fact]
    public void DisposedBatchRejectsReadsAndRepeatedDisposalDoesNotReleaseTwice()
    {
        // Arrange
        var scope = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 2 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var batch = new GraphEdgeBatch<string, string>(scope, 1);
        batch.Append("neighbor", "edge", EdgeKind.Directed);

        // Act
        batch.Dispose();
        batch.Dispose();
        var failure = Record.Exception(() => batch.Count);

        // Assert
        Assert.IsType<ObjectDisposedException>(failure);
        Assert.Equal(0, scope.RetainedRecords);
    }

    [Fact]
    public async Task ExactProofCanFinishAtBothCardinalLimitsWithoutAnEofAllocation()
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
    public async Task BooleanSearchNeedsNoPredecessorArena()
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

    [Fact]
    public async Task DirectEdgeOutputsDoNotRetainAnUnusedNodeDiscoveryHistory()
    {
        // Arrange
        var nodes = new int[21];
        var edges = new TestEdge<int>[20];

        for (var index = 0; index < nodes.Length; index++)
        {
            nodes[index] = index;

            if (index > 0)
            {
                edges[index - 1] = new TestEdge<int>(index, 0, index);
            }
        }

        var source = new GraphReadSourceFixture<int>(nodes, edges) { BatchSize = 1 };
        var traversal = new GraphTraversal<string, int, int>(source);
        var options = new GraphQueryOptions { MaxRetainedSearchStates = 44 };

        // Act
        var values = await traversal.EdgesAsync(
            0,
            options: options,
            direction: GraphTraversalDirection.Forward,
            outputPredicate: null,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(20, values.Count);
        Assert.Equal(1, source.OpenCalls);
        Assert.Equal(0, source.LastExecution!.RetainedRecords);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RejectedTransitionIsChargedExactlyOnceAtItsActualExaminingStage(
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
    public async Task ExploratoryTransitionStopIsUnknownRatherThanFalse()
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
    public async Task EarlierExecutionBudgetFailureRemainsTheSameSourceErrorForEveryExploratoryTerminal(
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

    [Fact]
    public async Task ExploratorySetTransfersOnlyOutputsAlreadyRetainedBeforeTheStop()
    {
        // Arrange
        var source = GraphTraversalTests.Chain();
        var traversal = new GraphTraversal<string, int, int>(source);
        var options = new GraphQueryOptions { MaxRetainedSearchStates = 8 };

        // Act
        var result = await traversal.ExploreReachableAsync(
            0,
            options: options,
            direction: GraphTraversalDirection.Forward,
            includeAnchor: false,
            outputPredicate: null,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(
            1,
            Assert.Single(result)
                .Key);

        Assert.False(result.IsComplete);
        Assert.Equal(GraphStopReason.RetainedStateLimit, result.StopReason);
        Assert.Equal(0, source.LastExecution!.RetainedRecords);
    }

    [Fact]
    public async Task ExactModeThrowsForTheSameIncompleteSet()
    {
        // Arrange
        var source = GraphTraversalTests.Chain();
        var traversal = new GraphTraversal<string, int, int>(source);
        var options = new GraphQueryOptions { MaxRetainedSearchStates = 8 };

        // Act
        var failure = await Record.ExceptionAsync(async () =>
            await traversal.ReachableAsync(
                0,
                options: options,
                direction: GraphTraversalDirection.Forward,
                includeAnchor: false,
                outputPredicate: null,
                cancellationToken: TestContext.Current.CancellationToken));

        // Assert
        Assert.IsType<GraphBudgetExceededException>(failure);
        Assert.Equal(0, source.LastExecution!.RetainedRecords);
        Assert.Equal(0, source.LiveCursors);
    }

    [Fact]
    public async Task AReadFaultAndCursorCleanupFaultRetainBothOriginalObjects()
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

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CleanupBudgetExceptionIsNeverConvertedToExploratorySuccess(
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
    public async Task CurrentExecutionBudgetFailureDuringCleanupRemainsAnError(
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
    public async Task CleanupFaultPreventsSuccessfulPartialAnswer()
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
    public async Task FailedOpenReturnsCursorReservationAndActiveFrontierOwnership()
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
    public async Task CancellationDuringSuspendedOpenReleasesItsReservedRecord()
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
    public async Task CancellationDuringSuspendedReadClosesTheCursorAndReleasesAllRecords()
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
    public async Task SuccessfulTerminalAwaitsGenuinelySuspendedCursorDisposal()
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
    public async Task SuspendedCleanupFaultRetainsItsIdentityAlongsideTheReadFault()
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
    public async Task StreamClockStartsAtFirstDemandAndIncludesConsumerPause()
    {
        // Arrange
        var clock = new TraversalTestClock();
        var source = GraphTraversalTests.Chain();
        var traversal = new GraphTraversal<string, int, int>(source, timeProvider: clock);
        var options = new GraphQueryOptions
        {
            MaxElapsedTime = TimeSpan.FromTicks(10),
            MaxRetainedSearchStates = 100,
        };

        var stream = traversal.ReachableStream(
            0,
            includeAnchor: true,
            options: options,
            direction: GraphTraversalDirection.Forward,
            outputPredicate: null,
            cancellationToken: TestContext.Current.CancellationToken);

        // Act
        clock.Advance(100);
        var enumerator = stream.GetAsyncEnumerator(TestContext.Current.CancellationToken);
        var first = await enumerator.MoveNextAsync();
        var firstValue = enumerator.Current;
        clock.Advance(10);
        var failure = await Record.ExceptionAsync(async () => await enumerator.MoveNextAsync());
        await enumerator.DisposeAsync();

        // Assert
        Assert.True(first);
        Assert.Equal(0, firstValue.Key);
        Assert.Equal(
            GraphBudgetKind.ElapsedTime,
            Assert.IsType<GraphBudgetExceededException>(failure)
                .Budget);

        Assert.Equal(0, source.LastExecution!.RetainedRecords);
        Assert.Equal(0, source.LiveCursors);
    }

    [Fact]
    public async Task EarlyStreamDisposalReleasesHeldOutputAndAllReadOwners()
    {
        // Arrange
        var source = GraphTraversalTests.Chain();
        var traversal = new GraphTraversal<string, int, int>(source);
        var options = new GraphQueryOptions { MaxRetainedSearchStates = 100 };
        var enumerator = traversal
            .ReachableStream(
                0,
                options: options,
                direction: GraphTraversalDirection.Forward,
                includeAnchor: false,
                outputPredicate: null,
                cancellationToken: TestContext.Current.CancellationToken)
            .GetAsyncEnumerator(TestContext.Current.CancellationToken);

        // Act
        var first = await enumerator.MoveNextAsync();
        var value = enumerator.Current;
        var liveBeforeDispose = source.LiveCursors;
        await enumerator.DisposeAsync();

        // Assert
        Assert.True(first);
        Assert.Equal(1, value.Key);
        Assert.Equal(1, liveBeforeDispose);
        Assert.Equal(0, source.LastExecution!.RetainedRecords);
        Assert.Equal(0, source.LiveCursors);
        Assert.False(source.ReaderOpen);
    }

    [Fact]
    public async Task ElapsedTimeSpentDuringCleanupCannotBecomeAnExactSuccessfulAnswer()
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
    public async Task GenuineSuspendedOpenAndReadCompleteSequentiallyBeforeReturningAnAnswer()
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

    [Fact]
    public async Task CancellationRemainsAnErrorInExploratoryMode()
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

    [Fact]
    public async Task AccountingInvariantFaultsStillAttemptEveryOwnerAndPreserveTheNativeCleanupFailure()
    {
        // Arrange
        var nativeCleanup = new InvalidOperationException("native cleanup");
        GraphReadSourceFixture<int>? source = null;
        source = new GraphReadSourceFixture<int>(s_nodesZeroOne, new[] { new TestEdge<int>(1, 0, 1) })
        {
            DisposeFailure = nativeCleanup,
            OnDispose = () =>
            {
                // WHY: Deliberately violate source ownership to probe exceptional release, not normal accounting.
                // WHY: This deterministic probe intentionally observes live state changes during execution.
                // ReSharper disable once AccessToModifiedClosure
                var execution = source!.LastExecution!;
                execution.Release(execution.RetainedRecords!.Value);
            },
        };

        var traversal = new GraphTraversal<string, int, int>(source);
        var options = new GraphQueryOptions { MaxRetainedSearchStates = 100 };

        // Act
        var failure = await Record.ExceptionAsync(async () =>
            await traversal.ExploreReachableAsync(
                0,
                options: options,
                direction: GraphTraversalDirection.Forward,
                includeAnchor: false,
                outputPredicate: null,
                cancellationToken: TestContext.Current.CancellationToken));

        // Assert
        var failures = Assert
            .IsType<AggregateException>(failure)
            .Flatten()
            .InnerExceptions;

        Assert.Contains(nativeCleanup, failures);
        Assert.Equal(4, failures.Count);
        Assert.Equal(0, source.LiveCursors);
        Assert.False(source.ReaderOpen);
    }

    [Fact]
    public async Task StreamReleaseInvariantFaultCannotBeMaskedByCursorCleanupFailure()
    {
        // Arrange
        var nativeCleanup = new InvalidOperationException("native cleanup");
        var source = new GraphReadSourceFixture<int>(s_nodesZeroOne, new[] { new TestEdge<int>(1, 0, 1) })
        {
            DisposeFailure = nativeCleanup,
        };

        var traversal = new GraphTraversal<string, int, int>(source);
        var options = new GraphQueryOptions { MaxRetainedSearchStates = 100 };
        var enumerator = traversal
            .ReachableStream(
                0,
                options: options,
                direction: GraphTraversalDirection.Forward,
                includeAnchor: false,
                outputPredicate: null,
                cancellationToken: TestContext.Current.CancellationToken)
            .GetAsyncEnumerator(TestContext.Current.CancellationToken);

        // Act
        var first = await enumerator.MoveNextAsync();
        var execution = source.LastExecution!;

        // WHY: Deliberately steal all reservations to force release faults in every held owner.
        execution.Release(execution.RetainedRecords!.Value);
        var failure = await Record.ExceptionAsync(async () => await enumerator.DisposeAsync());

        // Assert
        Assert.True(first);
        var failures = Assert
            .IsType<AggregateException>(failure)
            .Flatten()
            .InnerExceptions;

        Assert.Contains(nativeCleanup, failures);
        Assert.Equal(5, failures.Count);
        Assert.Equal(0, source.LiveCursors);
        Assert.False(source.ReaderOpen);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task HostHardTransitionLimitConstrainsAGenerousExactCall(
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
        var failure = await Record.ExceptionAsync(async () =>
            await traversal.CanReachAsync(
                0,
                2,
                options: call,
                direction: GraphTraversalDirection.Forward,
                cancellationToken: TestContext.Current.CancellationToken));

        // Assert
        Assert.Equal(
            GraphBudgetKind.ExaminedTransitions,
            Assert.IsType<GraphBudgetExceededException>(failure)
                .Budget);

        Assert.Equal(hardLimit, source.LastExecution!.ExaminedTransitions);
        Assert.Equal(0, source.LiveCursors);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task HostHardTransitionLimitMakesAGenerousExploratoryCallExplicitlyUndecided(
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

    [Fact]
    public async Task OmittedCallLimitConsumesTheConfiguredHostDefault()
    {
        // Arrange
        var source = GraphTraversalTests.Chain();
        var traversal = new GraphTraversal<string, int, int>(
            source,
            defaults: new GraphQueryOptions { MaxExaminedTransitions = 1 });

        // Act
        var failure = await Record.ExceptionAsync(async () =>
            await traversal.CanReachAsync(
                0,
                2,
                direction: GraphTraversalDirection.Forward,
                options: null,
                cancellationToken: TestContext.Current.CancellationToken));

        // Assert
        Assert.Equal(
            GraphBudgetKind.ExaminedTransitions,
            Assert.IsType<GraphBudgetExceededException>(failure)
                .Budget);

        Assert.Equal(1, source.LastExecution!.ExaminedTransitions);
    }

    [Fact]
    public async Task ExplicitCallLimitReplacesAHostDefaultWhenNoHardLimitConstrainsIt()
    {
        // Arrange
        var source = GraphTraversalTests.Chain();
        var traversal = new GraphTraversal<string, int, int>(
            source,
            defaults: new GraphQueryOptions { MaxExaminedTransitions = 0 });

        var call = new GraphQueryOptions { MaxExaminedTransitions = 100 };

        // Act
        var reachable = await traversal.CanReachAsync(
            0,
            2,
            options: call,
            direction: GraphTraversalDirection.Forward,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.True(reachable);
        Assert.Equal(2, source.LastExecution!.ExaminedTransitions);
    }
}
