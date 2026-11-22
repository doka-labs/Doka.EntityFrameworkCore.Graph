namespace Doka.Graph.Tests;

/// <summary>Checks both search directions against independent finite shortest-path relation algebra.</summary>
public sealed class GraphBidirectionalSearchTests
{
    // WHY: These literal inputs are only read or copied; sharing avoids per-case array allocations.
    private static readonly int[] s_expectedEdgeKeysFiveToSeven = [5, 6, 7];
    private static readonly int[] s_nodesZeroOne = [0, 1];
    private static readonly int[] s_nodesZeroOneTwo = [0, 1, 2];

    /// <summary>Enumerates complete directed three-node graphs and representative undirected/mixed graphs.</summary>
    public static TheoryData<int, int, int> Cases
    {
        get
        {
            var cases = new TheoryData<int, int, int>();

            for (var mask = 0; mask < 512; mask++)
            {
                cases.Add(mask, (int)GraphKind.Directed, (int)GraphTraversalDirection.Forward);
                cases.Add(mask, (int)GraphKind.Directed, (int)GraphTraversalDirection.Reverse);

                if (mask < 64)
                {
                    foreach (var kind in new[] { GraphKind.Undirected, GraphKind.Mixed })
                    {
                        cases.Add(mask, (int)kind, (int)GraphTraversalDirection.Forward);
                        cases.Add(mask, (int)kind, (int)GraphTraversalDirection.Reverse);
                    }
                }
            }

            return cases;
        }
    }

    /// <summary>Preserves minimum hops and real original witnesses, including cycles and mixed orientations.</summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task ShortestPathAsync_PairCandidate_MatchesIndependentShortestRelation(
        int mask,
        int kindValue,
        int directionValue
    )
    {
        // Arrange
        var kind = (GraphKind)kindValue;
        var direction = (GraphTraversalDirection)directionValue;
        var originals = Edges(mask, kind);
        var expected = Distance(originals, direction, 0, 2);
        var source = new GraphReadSourceFixture<int>(
            s_nodesZeroOneTwo,
            originals,
            new GraphRules(kind, true, true));

        var options = new GraphQueryOptions
        {
            MaxRetainedSearchStates = 1000,
            Algorithms = new GraphAlgorithmOptions { BidirectionalPairs = true },
        };

        // Act
        var result = await new GraphTraversal<string, int, int>(source).ShortestPathAsync(
            0,
            2,
            direction,
            options,
            TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(expected >= 0, result.Path is not null);
        Assert.Equal(0L, source.LastExecution!.RetainedRecords);
        Assert.Equal(0, source.LiveCursors);
        Assert.False(source.ReaderOpen);

        if (result.Path is { } path)
        {
            Assert.Equal(expected, path.Count);
            Assert.Equal(0, path.Start.Key);
            Assert.Equal(2, path.End.Key);

            for (var index = 0; index < path.Count; index++)
            {
                var step = path[index];
                var original = Assert.Single(originals, edge => edge.Key == step.Edge.Key);
                Assert.Equal(original.Source, step.Edge.Source);
                Assert.Equal(original.Target, step.Edge.Target);
                Assert.Equal(original.Kind, step.Edge.Kind);
                Assert.Equal(
                    index == 0
                        ? 0
                        : path[index - 1].To.Key,
                    step.From.Key);

                if (original.Kind is EdgeKind.Directed)
                {
                    Assert.Equal(direction is GraphTraversalDirection.Reverse, step.IsReversed);
                }
            }
        }
    }

    /// <summary>A small opposite frontier cannot justify stopping after an arbitrary longer first meeting.</summary>
    [Fact]
    public async Task ShortestPathAsync_UnequalLayerSizes_StillChooseTheShorterCompleteConnection()
    {
        // Arrange
        var edges = new List<TestEdge<int>>
        {
            new(1, 0, 1),
            new(2, 1, 2),
            new(3, 2, 3),
            new(4, 3, 9),
            new(5, 0, 4),
            new(6, 4, 8),
            new(7, 8, 9),
        };

        for (var node = 10; node < 25; node++)
        {
            edges.Add(new TestEdge<int>(node, 0, node));
        }

        var source = new GraphReadSourceFixture<int>(
            Enumerable
                .Range(0, 25)
                .ToArray(),
            edges);

        var options = new GraphQueryOptions { Algorithms = new GraphAlgorithmOptions { BidirectionalPairs = true } };

        // Act
        var result = await new GraphTraversal<string, int, int>(source).ShortestPathAsync(
            0,
            9,
            options: options,
            direction: GraphTraversalDirection.Forward,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(s_expectedEdgeKeysFiveToSeven, result.Path!.Select(step => step.Edge.Key));
        Assert.Equal(0, source.LiveCursors);
    }

    /// <summary>Exact exhausted work reports its owned budget failure and relinquishes both search balls.</summary>
    [Fact]
    public async Task CanReachAsync_ExhaustedSharedBudget_ReleasesBothSidesWithoutAFalseAnswer()
    {
        // Arrange
        var source = new GraphReadSourceFixture<int>(
            s_nodesZeroOneTwo,
            new[] { new TestEdge<int>(1, 0, 1), new TestEdge<int>(2, 1, 2) });

        var options = new GraphQueryOptions
        {
            MaxExaminedTransitions = 0,
            MaxRetainedSearchStates = 100,
            Algorithms = new GraphAlgorithmOptions { BidirectionalPairs = true },
        };

        // Act
        var failure = await Record.ExceptionAsync(async () =>
            await new GraphTraversal<string, int, int>(source).CanReachAsync(
                0,
                2,
                options: options,
                direction: GraphTraversalDirection.Forward,
                cancellationToken: TestContext.Current.CancellationToken));

        // Assert
        Assert.IsType<GraphBudgetExceededException>(failure);
        Assert.Equal(0L, source.LastExecution!.RetainedRecords);
        Assert.Equal(0, source.LiveCursors);
    }

    /// <summary>Native read and independent cursor-cleanup failures both remain observable.</summary>
    [Fact]
    public async Task CanReachAsync_ReadAndCleanupFailures_KeepTheirOriginalIdentity()
    {
        // Arrange
        var primary = new InvalidOperationException("primary");
        var cleanup = new InvalidOperationException("cleanup");
        var source = new GraphReadSourceFixture<int>(s_nodesZeroOne, new[] { new TestEdge<int>(1, 0, 1) })
        {
            ReadFailure = primary,
            DisposeFailure = cleanup,
        };

        var options = new GraphQueryOptions
        {
            MaxRetainedSearchStates = 100,
            Algorithms = new GraphAlgorithmOptions { BidirectionalPairs = true },
        };

        // Act
        var failure = await Record.ExceptionAsync(async () =>
            await new GraphTraversal<string, int, int>(source).CanReachAsync(
                0,
                1,
                options: options,
                direction: GraphTraversalDirection.Forward,
                cancellationToken: TestContext.Current.CancellationToken));

        // Assert
        var aggregate = Assert
            .IsType<AggregateException>(failure)
            .Flatten();

        Assert.Contains(primary, aggregate.InnerExceptions);
        Assert.Contains(cleanup, aggregate.InnerExceptions);
        Assert.Equal(0L, source.LastExecution!.RetainedRecords);
        Assert.Equal(0, source.LiveCursors);
    }

    private static List<TestEdge<int>> Edges(
        int mask,
        GraphKind kind
    )
    {
        var edges = new List<TestEdge<int>>();

        for (var index = 0; index < 9; index++)
        {
            if ((mask & (1 << index)) != 0)
            {
                var edgeKind = kind is GraphKind.Undirected || (kind is GraphKind.Mixed && index % 2 == 0)
                    ? EdgeKind.Undirected
                    : EdgeKind.Directed;

                edges.Add(new TestEdge<int>(index + 1, index / 3, index % 3, edgeKind));
            }
        }

        return edges;
    }

    private static int Distance(
        List<TestEdge<int>> edges,
        GraphTraversalDirection direction,
        int start,
        int target
    )
    {
        var distances = new int[3, 3];

        for (var from = 0; from < 3; from++)
        {
            for (var to = 0; to < 3; to++)
            {
                distances[from, to] = from == to
                    ? 0
                    : 100;
            }
        }

        // WHY: Read indexed stored edges directly while initializing the independent distance matrix.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < edges.Count; index++)
        {
            var edge = edges[index];
            var from = direction is GraphTraversalDirection.Forward
                ? edge.Source
                : edge.Target;

            var to = direction is GraphTraversalDirection.Forward
                ? edge.Target
                : edge.Source;

            distances[from, to] = Math.Min(distances[from, to], 1);

            if (edge.Kind is EdgeKind.Undirected)
            {
                distances[to, from] = Math.Min(distances[to, from], 1);
            }
        }

        for (var middle = 0; middle < 3; middle++)
        {
            for (var from = 0; from < 3; from++)
            {
                for (var to = 0; to < 3; to++)
                {
                    distances[from, to] = Math.Min(
                        distances[from, to],
                        distances[from, middle] + distances[middle, to]);
                }
            }
        }

        return distances[start, target] == 100
            ? -1
            : distances[start, target];
    }
}
