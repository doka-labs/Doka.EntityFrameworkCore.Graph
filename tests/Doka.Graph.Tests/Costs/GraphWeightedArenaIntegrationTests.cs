namespace Doka.Graph.Tests;

public sealed class GraphWeightedArenaIntegrationTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Improve_SharedArena_PreservesEveryWeightedScalarInBothQueueAndRoundModes(
        bool enqueue
    )
    {
        // Arrange
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 20 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var state = new GraphWeightedState<string, string, long, ExactInteger, GraphLongCostArithmetic>(
            execution,
            StringComparer.OrdinalIgnoreCase);

        var start = state.Seed("A", enqueue);

        if (!enqueue)
        {
            state.BeginRound();
        }

        var edge = new GraphCostArc<string, string, long>(
            "B",
            "original-edge",
            EdgeKind.Undirected,
            7,
            true,
            true,
            true,
            true,
            false);

        // Act
        var child = state.Improve(start, in edge, ExactInteger.From(7), enqueue);

        if (!enqueue)
        {
            state.CompleteRound();
        }

        var node = state.Node(child);
        var cost = state
            .Cost(child)
            .ToInt64();

        var hops = state.Hops(child);
        var parent = state.Parent(child);
        var original = state.Edge(child);
        var kind = state.Kind(child);
        var reversed = state.IsReversed(child);
        var found = state.TryCurrent("b", out var current);
        var retained = execution.RetainedRecords;
        state.Dispose();

        // Assert
        Assert.Equal("B", node);
        Assert.Equal(7, cost);
        Assert.Equal(1, hops);
        Assert.Equal(start, parent);
        Assert.Equal("original-edge", original);
        Assert.Equal(EdgeKind.Undirected, kind);
        Assert.True(reversed);
        Assert.True(found);
        Assert.Equal(child, current);
        Assert.Equal(
            enqueue
                ? 6
                : 4,
            retained);

        Assert.Equal(0, execution.RetainedRecords);
        Assert.False(state.CleanupFailed);
    }

    [Fact]
    public void BeginExpansion_StaleQueuedVersion_RetainsItsOldPayloadAndParentUntilItsActualPopFinishes()
    {
        // Arrange
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 8 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var state = new GraphWeightedState<int, int, long, ExactInteger, GraphLongCostArithmetic>(
            execution,
            EqualityComparer<int>.Default);

        var start = state.Seed(0, true);
        Assert.True(state.BeginExpansion(out var activeStart));
        var oldEdge = Arc(1, 11, 10);
        var newEdge = Arc(1, 12, 1);
        var old = state.Improve(start, in oldEdge, ExactInteger.From(10), true);
        var replacement = state.Improve(start, in newEdge, ExactInteger.From(1), true);
        state.EndExpansion();

        // Act
        var next = state.BeginExpansion(out var best);
        state.EndExpansion();
        var last = state.BeginExpansion(out var stale);
        var isCurrent = state.IsCurrent(stale);
        var oldCost = state
            .Cost(stale)
            .ToInt64();

        var oldOriginal = state.Edge(stale);
        var oldParent = state.Parent(stale);
        var beforeRelease = execution.RetainedRecords;
        state.EndExpansion();
        var afterRelease = execution.RetainedRecords;

        // WHY: Record.Exception completes this callback before state is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var retired = Record.Exception(() => state.Node(old));
        state.Dispose();

        // Assert
        Assert.Equal(start, activeStart);
        Assert.True(next);
        Assert.True(last);
        Assert.Equal(replacement, best);
        Assert.Equal(old, stale);
        Assert.False(isCurrent);
        Assert.Equal(10, oldCost);
        Assert.Equal(11, oldOriginal);
        Assert.Equal(start, oldParent);
        Assert.Equal(6, beforeRelease);
        Assert.Equal(4, afterRelease);
        Assert.IsType<InvalidOperationException>(retired);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Fact]
    public void Improve_ACompleted_RoundRemainsTheInputUntilItsReplacementMapIsFullyPublished()
    {
        // Arrange
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 10 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var state = new GraphWeightedState<int, int, long, ExactInteger, GraphLongCostArithmetic>(
            execution,
            EqualityComparer<int>.Default);

        var start = state.Seed(0, false);
        state.BeginRound();
        var oldEdge = Arc(1, 11, 10);
        var old = state.Improve(start, in oldEdge, ExactInteger.From(10), false);
        var firstInputExcludedCandidate = !state.Current.ContainsKey(1);
        state.CompleteRound();
        state.BeginRound();
        var newEdge = Arc(1, 12, 1);

        // Act
        var replacement = state.Improve(start, in newEdge, ExactInteger.From(1), false);
        var beforePublication = state.Current[1];
        var oldCost = state
            .Cost(old)
            .ToInt64();

        state.CompleteRound();
        var afterPublication = state.Current[1];

        // WHY: Record.Exception completes this callback before state is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var retired = Record.Exception(() => state.Node(old));
        var retained = execution.RetainedRecords;
        state.Dispose();

        // Assert
        Assert.True(firstInputExcludedCandidate);
        Assert.Equal(old, beforePublication);
        Assert.Equal(10, oldCost);
        Assert.Equal(replacement, afterPublication);
        Assert.IsType<InvalidOperationException>(retired);
        Assert.Equal(4, retained);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Improve_EqualCostAndHopCandidates_DoNotCreateAnotherPayloadOrChangeOriginalHistory(
        bool enqueue
    )
    {
        // Arrange
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 8 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var state = new GraphWeightedState<int, int, long, ExactInteger, GraphLongCostArithmetic>(
            execution,
            EqualityComparer<int>.Default);

        var start = state.Seed(0, enqueue);

        if (!enqueue)
        {
            state.BeginRound();
        }

        var first = Arc(1, 11, 4);
        var equal = Arc(1, 12, 4);
        var original = state.Improve(start, in first, ExactInteger.From(4), enqueue);
        var before = execution.RetainedRecords;

        // Act
        var rejected = state.Improve(start, in equal, ExactInteger.From(4), enqueue);
        var after = execution.RetainedRecords;
        var edge = state.Edge(original);
        state.Dispose();

        // Assert
        Assert.Equal(-1, rejected);
        Assert.Equal(before, after);
        Assert.Equal(11, edge);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Theory]
    [InlineData(false, 1, 0)]
    [InlineData(true, 2, 2)]
    public void Seed_FailedSeedPublication_RetainsOnlyActualPublishedOwnersUntilCleanup(
        bool enqueue,
        long cap,
        long expectedAfterFailure
    )
    {
        // Arrange
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = cap },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var state = new GraphWeightedState<int, int, long, ExactInteger, GraphLongCostArithmetic>(
            execution,
            EqualityComparer<int>.Default);

        // Act
        // WHY: Record.Exception completes this callback before state is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var error = Record.Exception(() => state.Seed(0, enqueue));
        var retained = execution.RetainedRecords;
        state.Dispose();

        // Assert
        Assert.IsType<GraphBudgetExceededException>(error);
        Assert.Equal(expectedAfterFailure, retained);
        Assert.False(state.CleanupFailed);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MinimumSignedCostAsync_PublicDecimalSearch_StillUsesExactCostsAndTheSameOwnedWitness(
        bool allowNegative
    )
    {
        // Arrange
        var firstCost = allowNegative
            ? -0.1m
            : 0.1m;

        var expected = allowNegative
            ? 0.1m
            : 0.3m;

        var source = new GraphCostReadSourceFixture<int, decimal>(
            [0, 1, 2],
            [
                new CostTestEdge<int, decimal>(11, 0, 1, firstCost),
                new CostTestEdge<int, decimal>(12, 1, 2, 0.2m),
                new CostTestEdge<int, decimal>(13, 0, 2, 0.4m),
            ]);

        var traversal = GraphCostTraversal.ForDecimal(source);
        var options = new GraphQueryOptions { MaxRetainedSearchStates = 1000 };

        // Act
        var path = allowNegative
            ? (await traversal.MinimumSignedCostAsync(
                0,
                2,
                options: options,
                direction: GraphTraversalDirection.Forward,
                cancellationToken: TestContext.Current.CancellationToken)).Path
            : (await traversal.MinimumCostAsync(
                0,
                2,
                options: options,
                direction: GraphTraversalDirection.Forward,
                cancellationToken: TestContext.Current.CancellationToken)).Path;

        // Assert
        Assert.NotNull(path);
        Assert.Equal(expected, path.Cost);
        Assert.Equal(2, path.Count);
        Assert.Equal(11, path.Path[0].Edge.Key);
        Assert.Equal(12, path.Path[1].Edge.Key);
        Assert.Equal(0, source.LastExecution!.RetainedRecords);
        Assert.Equal(0, source.LiveCursors);
    }

    private static GraphCostArc<int, int, long> Arc(
        int neighbor,
        int original,
        long cost
    ) => new(
        neighbor,
        original,
        EdgeKind.Directed,
        cost,
        true,
        false,
        true,
        true,
        false);
}
