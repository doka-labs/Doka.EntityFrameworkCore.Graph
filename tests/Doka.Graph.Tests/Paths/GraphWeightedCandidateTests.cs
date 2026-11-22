namespace Doka.Graph.Tests;

/// <summary>Checks real weighted candidate ownership, exact compensation and failure boundaries.</summary>
public sealed class GraphWeightedCandidateTests
{
    // WHY: These literal inputs are only read or copied; sharing avoids per-case array allocations.
    private static readonly int[] s_expectedEdgeKeysOneToThree = [1, 2, 3];
    private static readonly int[] s_expectedEdgeKeysTwentyAndOneTwenty = [20, 120];
    private static readonly int[] s_expectedEdgeKeysTwentyTwoElevenThirty = [22, 11, 30];
    private readonly ITestOutputHelper _output;

    public GraphWeightedCandidateTests(
        ITestOutputHelper output
    )
    {
        _output = output;
    }

    /// <summary>Names the reference and independent signed candidate combinations.</summary>
    public static IEnumerable<TheoryDataRow<int>> SignedStrategies
    {
        get
        {
            // WHY: Yield the signed strategy's literal case codes directly from this fixture-owned inventory.
            // ReSharper disable once LoopCanBeConvertedToQuery
            foreach (var strategy in new[]
                {
                    0,
                    1,
                    2,
                    5,
                    6,
                })
            {
                yield return new TheoryDataRow<int>(strategy);
            }
        }
    }

    /// <summary>Names exact/compact and duplicate/indexed nonnegative combinations.</summary>
    public static IEnumerable<TheoryDataRow<int>> NonnegativeStrategies
    {
        get
        {
            // WHY: Yield the four literal nonnegative strategy codes directly from this fixture-owned inventory.
            // ReSharper disable once LoopCanBeConvertedToQuery
            foreach (var strategy in new[] { 0, 4, 8, 12 })
            {
                yield return new TheoryDataRow<int>(strategy);
            }
        }
    }

    /// <summary>Supplies actual owner failures for signed and nonnegative candidate routes.</summary>
    public static IEnumerable<TheoryDataRow<int>> FailureStrategies
    {
        get
        {
            // WHY: Yield the literal failure-route codes directly from this fixture-owned inventory.
            // ReSharper disable once LoopCanBeConvertedToQuery
            foreach (var candidate in new[]
                {
                    0,
                    1,
                    2,
                    5,
                    6,
                    8,
                    12,
                    16,
                    20,
                    24,
                    28,
                })
            {
                yield return new TheoryDataRow<int>(candidate);
            }
        }
    }

    [Theory]
    [MemberData(nameof(SignedStrategies))]
    public async Task MinimumSignedCostAsync_MixedScaleCompensatedPrefix_WidensWithoutChangingTheExactWinner(
        int candidate
    )
    {
        // Arrange
        var source = new GraphCostReadSourceFixture<int, decimal>(
            [0, 1, 2, 3],
            [
                new CostTestEdge<int, decimal>(1, 0, 1, decimal.MaxValue),
                new CostTestEdge<int, decimal>(2, 1, 2, 0.0000000000000000000000000001m),
                new CostTestEdge<int, decimal>(3, 2, 3, -decimal.MaxValue),
                new CostTestEdge<int, decimal>(4, 0, 3, 1m),
            ]);

        var strategy = (GraphCostSearchStrategy)candidate;
        var options = new GraphQueryOptions { MaxRetainedSearchStates = 10000 };

        // Act
        var result = (strategy & GraphCostSearchStrategy.CompactArithmetic) != 0
            ? await GraphCostTraversal
                .ForCompactDecimal(source, strategy: strategy)
                .MinimumSignedCostAsync(
                    0,
                    3,
                    options: options,
                    direction: GraphTraversalDirection.Forward,
                    cancellationToken: TestContext.Current.CancellationToken)
            : await GraphCostTraversal
                .ForDecimal(source, strategy: strategy)
                .MinimumSignedCostAsync(
                    0,
                    3,
                    options: options,
                    direction: GraphTraversalDirection.Forward,
                    cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(GraphSignedCostOutcome.Found, result.Outcome);
        Assert.Equal(0.0000000000000000000000000001m, result.Path!.Cost);
        Assert.Equal(s_expectedEdgeKeysOneToThree, result.Path.Path.Select(step => step.Edge.Key));
        Assert.Equal(0, source.LiveCursors);
        Assert.Equal(0, source.LastExecution!.RetainedRecords);
    }

    [Theory]
    [MemberData(nameof(SignedStrategies))]
    public async Task MinimumSignedCostAsync_IrrelevantMissingNegativeCycle_DoesNotValidateOrDestroyAFiniteRoute(
        int candidate
    )
    {
        // Arrange
        var source = new GraphCostReadSourceFixture<int, long>(
            [0, 1, 2, 3],
            [
                new CostTestEdge<int, long>(1, 0, 1, 5),
                new CostTestEdge<int, long>(2, 0, 2, 0, HasCost: false),
                new CostTestEdge<int, long>(3, 2, 3, -2),
                new CostTestEdge<int, long>(4, 3, 2, 1),
            ]);

        var strategy = (GraphCostSearchStrategy)candidate;

        // Act
        var result = (strategy & GraphCostSearchStrategy.CompactArithmetic) != 0
            ? await GraphCostTraversal
                .ForCompactLong(source, strategy: strategy)
                .MinimumSignedCostAsync(
                    0,
                    1,
                    direction: GraphTraversalDirection.Forward,
                    options: null,
                    cancellationToken: TestContext.Current.CancellationToken)
            : await GraphCostTraversal
                .ForLong(source, strategy: strategy)
                .MinimumSignedCostAsync(
                    0,
                    1,
                    direction: GraphTraversalDirection.Forward,
                    options: null,
                    cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(GraphSignedCostOutcome.Found, result.Outcome);
        Assert.Equal(5L, result.Path!.Cost);
        Assert.Equal(
            1,
            Assert.Single(result.Path.Path)
                .Edge.Key);

        Assert.Equal(0, source.LiveCursors);
    }

    [Theory]
    [MemberData(nameof(NonnegativeStrategies))]
    public async Task MinimumCostAsync_RepeatedImprovements_RetainTheExactHopWinnerAndReportWholeSearchDiagnostics(
        int candidate
    )
    {
        // Arrange
        var edges = new List<CostTestEdge<int, long>>();

        for (var index = 1; index <= 20; index++)
        {
            edges.Add(new CostTestEdge<int, long>(index, 0, index, index));
            edges.Add(new CostTestEdge<int, long>(100 + index, index, 21, 100 - 2 * index));
        }

        var source = new GraphCostReadSourceFixture<int, long>(
            Enumerable
                .Range(0, 22)
                .ToArray(),
            edges);

        var strategy = (GraphCostSearchStrategy)candidate;
        var options = new GraphQueryOptions
        {
            MaxRetainedSearchStates = 100000,
            MaxExaminedTransitions = 100000,
        };

        var observations = new GraphExecutionObservations();
        var diagnostics = new GraphCostDiagnostics { Observations = observations };

        // Act
        var result = (strategy & GraphCostSearchStrategy.CompactArithmetic) != 0
            ? await GraphCostTraversal
                .ForCompactLong(source, strategy: strategy, diagnostics: diagnostics)
                .MinimumCostAsync(
                    0,
                    21,
                    options: options,
                    direction: GraphTraversalDirection.Forward,
                    cancellationToken: TestContext.Current.CancellationToken)
            : await GraphCostTraversal
                .ForLong(source, strategy: strategy, diagnostics: diagnostics)
                .MinimumCostAsync(
                    0,
                    21,
                    options: options,
                    direction: GraphTraversalDirection.Forward,
                    cancellationToken: TestContext.Current.CancellationToken);

        var measured = observations.Capture();

        // Assert
        Assert.Equal(80L, result.Path!.Cost);
        Assert.Equal(s_expectedEdgeKeysTwentyAndOneTwenty, result.Path.Path.Select(step => step.Edge.Key));
        Assert.Equal(0, source.LastExecution!.RetainedRecords);
        Assert.Equal(0, source.LiveCursors);
        Assert.True(measured.IsValid);
        Assert.Equal(0, measured.ObservedRetained);
        Assert.All(measured.Capacities.ToArray(), capacity => Assert.Equal(0, capacity.Current));
        _output.WriteLine(
            JsonSerializer.Serialize(
                new
                {
                    strategy = strategy.ToString(),
                    nodes = 22,
                    originalEdges = edges.Count,
                    source.CostOpenCalls,
                    source.CostReadCalls,
                    source.ProjectedRows,
                    source.QualificationExaminations,
                    source.LastExecution.ExaminedTransitions,
                    source.LastExecution.PeakRetainedRecords,
                    source.LastExecution.RetainedRecords,
                    diagnostics.ExactValueBytes,
                    diagnostics.LabelPayloadBytes,
                    diagnostics.PriorityBytes,
                    measured.ObservedPeak,
                    capacities = measured.Capacities.ToArray(),
                    temporaryDatabaseRows = 0,
                    persistentDerivedRows = 0,
                }));
    }

    [Theory]
    [MemberData(nameof(SignedStrategies))]
    public async Task MinimumSignedCostAsync_WorkOrRetention_StopRetiresEveryCandidateOwner(
        int candidate
    )
    {
        // Arrange
        var source = new GraphCostReadSourceFixture<int, long>(
            [0, 1, 2],
            [
                new CostTestEdge<int, long>(1, 0, 1, 1),
                new CostTestEdge<int, long>(2, 1, 2, 1),
            ]);

        var strategy = (GraphCostSearchStrategy)candidate;
        var options = new GraphQueryOptions { MaxRetainedSearchStates = 5 };

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            if ((strategy & GraphCostSearchStrategy.CompactArithmetic) != 0)
            {
                await GraphCostTraversal
                    .ForCompactLong(source, strategy: strategy)
                    .MinimumSignedCostAsync(
                        0,
                        2,
                        options: options,
                        direction: GraphTraversalDirection.Forward,
                        cancellationToken: TestContext.Current.CancellationToken);
            }
            else
            {
                await GraphCostTraversal
                    .ForLong(source, strategy: strategy)
                    .MinimumSignedCostAsync(
                        0,
                        2,
                        options: options,
                        direction: GraphTraversalDirection.Forward,
                        cancellationToken: TestContext.Current.CancellationToken);
            }
        });

        // Assert
        Assert.IsType<GraphBudgetExceededException>(failure);
        Assert.Equal(0, source.LiveCursors);
        Assert.Equal(0, source.LastExecution!.RetainedRecords);
    }

    [Theory]
    [MemberData(nameof(FailureStrategies))]
    public async Task ForCompactLong_CandidateReadFailure_KeepsOriginalAndIndependentCleanupFailures(
        int candidate
    )
    {
        // Arrange
        var original = new InvalidOperationException("weighted-read-sentinel");
        var cleanup = new InvalidOperationException("weighted-cleanup-sentinel");
        var source = new GraphCostReadSourceFixture<int, long>([0, 1], [new CostTestEdge<int, long>(1, 0, 1, 1)])
        {
            ReadFailure = original,
            DisposeFailure = cleanup,
        };

        var strategy = (GraphCostSearchStrategy)candidate;
        var options = new GraphQueryOptions { MaxRetainedSearchStates = 10000 };
        var signed = candidate is not (8 or 12 or 16 or 20 or 24 or 28);

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            if ((strategy & GraphCostSearchStrategy.CompactArithmetic) != 0)
            {
                var traversal = GraphCostTraversal.ForCompactLong(source, strategy: strategy);

                if (signed)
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
            }
            else
            {
                var traversal = GraphCostTraversal.ForLong(source, strategy: strategy);

                if (signed)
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
            }
        });

        // Assert
        var aggregate = Assert
            .IsType<AggregateException>(failure)
            .Flatten();

        Assert.Contains(original, aggregate.InnerExceptions);
        Assert.Contains(cleanup, aggregate.InnerExceptions);
        Assert.Equal(0, source.LiveCursors);
        Assert.Equal(0, source.LastExecution!.RetainedRecords);
    }

    [Fact]
    public void Add_IndexedFrontier_HasOneOpenRecordPerNodeAndReplacesItsImmutableLabelAlias()
    {
        // Arrange
        var heap = new GraphIndexedFrontier<int, int>(EqualityComparer<int>.Default, Comparer<int>.Default);
        var outcomes = new List<(int Previous, int Count)>();
        var popped = new List<int>();

        // Act
        outcomes.Add((heap.Put(1, 10, 100), heap.Count));
        outcomes.Add((heap.Put(2, 20, 80), heap.Count));
        outcomes.Add((heap.Put(3, 30, 60), heap.Count));
        outcomes.Add((heap.Put(1, 11, 50), heap.Count));
        outcomes.Add((heap.Put(2, 21, 40), heap.Count));
        outcomes.Add((heap.Put(2, 22, 30), heap.Count));

        while (heap.TryPop(out var label))
        {
            popped.Add(label);
        }

        // Assert
        Assert.Equal(
            new[]
            {
                (-1, 1),
                (-1, 2),
                (-1, 3),
                (10, 3),
                (20, 3),
                (21, 3),
            },
            outcomes);

        Assert.Equal(s_expectedEdgeKeysTwentyTwoElevenThirty, popped);
        Assert.Equal(0, heap.Count);
    }

    [Fact]
    public void BeginExpansion_IndexedOwner_RetiresEveryAliasWhenTheNativeComparerFailsDuringDequeue()
    {
        // Arrange
        var comparer = new FaultingNodeComparer();
        var observations = new GraphExecutionObservations();
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 1000 },
            observations: observations,
            timeProvider: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var state = new GraphWeightedState<int, int, long, ExactInteger, GraphLongCostArithmetic>(
            execution,
            comparer,
            true);

        state.Seed(0, true);
        state.Seed(1, true);
        comparer.Armed = true;

        // Act
        var failure = Record.Exception(() => state.BeginExpansion(out _));
        var cleanup = Record.Exception(state.Dispose);
        var measured = observations.Capture();

        // Assert
        Assert.Same(comparer.Failure, failure);
        Assert.Null(cleanup);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.True(measured.IsValid);
        Assert.Equal(0, measured.ObservedRetained);
        Assert.All(measured.Capacities.ToArray(), capacity => Assert.Equal(0, capacity.Current));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Add_WorklistComparerFailure_PreservesThePrimaryAndRetiresOnlyItsOwnRecords(
        bool duringAdd
    )
    {
        // Arrange
        var comparer = new PersistentWorklistComparer();
        var observations = new GraphExecutionObservations();
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 1000 },
            observations: observations,
            timeProvider: null,
            cancellationToken: TestContext.Current.CancellationToken);

        execution.Retain(3);
        var work = new GraphWorklistCostSearch.Worklist<int>(execution, comparer);
        work.Add(1);
        work.Add(2);
        comparer.FailAfterSuccessfulHashes = duringAdd
            ? 1
            : 0;

        // Act
        var failure = duringAdd
            ? Record.Exception(() => work.Add(3))
            : Record.Exception(() => work.TryTake(out _));

        var cleanup = Record.Exception(work.Dispose);
        var unrelated = execution.RetainedRecords;
        execution.Release(3);
        var measured = observations.Capture();

        // Assert
        Assert.Same(comparer.Failure, failure);
        Assert.Null(cleanup);
        Assert.Equal(3, unrelated);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.True(measured.IsValid);
        Assert.Equal(0, measured.ObservedRetained);
        Assert.All(measured.Capacities.ToArray(), capacity => Assert.Equal(0, capacity.Current));
    }

    /// <summary>Continues throwing after the first hash failure so compensation cannot re-enter Host code.</summary>
    private sealed class PersistentWorklistComparer : IEqualityComparer<int>
    {
        internal int? FailAfterSuccessfulHashes { get; set; }
        internal Exception Failure { get; } = new InvalidOperationException("persistent-worklist-comparer-sentinel");

        public bool Equals(
            int left,
            int right
        ) => left == right;

        public int GetHashCode(
            int value
        )
        {
            if (FailAfterSuccessfulHashes is { } remaining)
            {
                if (remaining == 0)
                {
                    throw Failure;
                }

                FailAfterSuccessfulHashes = remaining - 1;
            }

            return value;
        }
    }

    /// <summary>Models an actual qualified key-comparison failure without changing the priority order.</summary>
    private sealed class FaultingNodeComparer : IEqualityComparer<int>
    {
        internal bool Armed { get; set; }
        internal Exception Failure { get; } = new InvalidOperationException("native-key-comparer-sentinel");

        public bool Equals(
            int left,
            int right
        ) => left == right;

        public int GetHashCode(
            int value
        )
        {
            if (Armed)
            {
                throw Failure;
            }

            return value;
        }
    }
}
