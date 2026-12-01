namespace Doka.Graph.Tests;

public sealed partial class GraphCostReadOwnershipTests
{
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
}
