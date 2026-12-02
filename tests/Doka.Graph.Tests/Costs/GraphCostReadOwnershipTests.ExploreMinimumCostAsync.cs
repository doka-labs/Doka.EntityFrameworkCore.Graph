namespace Doka.Graph.Tests;

public sealed partial class GraphCostReadOwnershipTests
{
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
}
