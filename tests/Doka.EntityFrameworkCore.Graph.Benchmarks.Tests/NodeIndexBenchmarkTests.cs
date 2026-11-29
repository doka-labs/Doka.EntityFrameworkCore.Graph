namespace Doka.EntityFrameworkCore.Graph.Benchmarks.Tests;

/// <summary>Checks complete workload outputs against separate exact-coordinate and tuple-order oracles.</summary>
public sealed class NodeIndexBenchmarkTests
{
    /// <summary>Verifies all spatial outputs independently of the benchmark's own linear scan implementation.</summary>
    [Theory]
    [InlineData(31, "nearest")]
    [InlineData(257, "nearest")]
    [InlineData(4096, "nearest")]
    [InlineData(31, "radius")]
    [InlineData(257, "radius")]
    [InlineData(4096, "radius")]
    [InlineData(31, "box")]
    [InlineData(257, "box")]
    [InlineData(4096, "box")]
    public void Reference_SpatialQueries_MatchAnIndependentExactOracle(
        int nodes,
        string operation
    )
    {
        // Arrange
        var benchmark = new NodeIndexKdBenchmarks
        {
            Nodes = nodes,
            Operation = operation,
        };

        benchmark.Setup();
        var expected = SpatialOracle(nodes, operation);

        // Act
        var reference = benchmark.Reference();
        var candidate = benchmark.Candidate();

        // Assert
        Assert.Equal(expected, Assert.IsType<int[]>(reference));
        Assert.Equal(expected, Assert.IsType<int[]>(candidate));
    }

    /// <summary>Verifies duplicate-key ties, ranges and restored updates with an independent oracle.</summary>
    [Theory]
    [InlineData(31, "find")]
    [InlineData(257, "find")]
    [InlineData(4096, "find")]
    [InlineData(31, "range")]
    [InlineData(257, "range")]
    [InlineData(4096, "range")]
    [InlineData(31, "update")]
    [InlineData(257, "update")]
    [InlineData(4096, "update")]
    public void Reference_OrderedQueries_MatchAnIndependentTupleOracle(
        int nodes,
        string operation
    )
    {
        // Arrange
        var benchmark = new NodeIndexOrderedBenchmarks
        {
            Nodes = nodes,
            Operation = operation,
        };

        benchmark.Setup();
        var expected = OrderedOracle(nodes, operation);

        // Act
        var reference = benchmark.Reference();
        var candidate = benchmark.Candidate();

        // Assert
        Assert.Equal(expected, Assert.IsType<int[]>(reference));
        Assert.Equal(expected, Assert.IsType<int[]>(candidate));
    }

    /// <summary>Builds preserve all point coordinates and ordered identities.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(257)]
    [InlineData(4096)]
    public void Reference_ActualBuilds_RetainTheCompleteInput(
        int nodes
    )
    {
        // Arrange
        var spatial = new NodeIndexKdBenchmarks { Nodes = nodes };
        var ordered = new NodeIndexOrderedBenchmarks { Nodes = nodes };
        spatial.Setup();
        ordered.Setup();

        // Act
        var flat = Assert.IsType<double[]>(spatial.Reference());
        var kd = Assert.IsType<GraphKdIndex<int, int>>(spatial.Candidate());
        var array = Assert.IsType<(long SortKey, int Node)[]>(ordered.Reference());
        var tree = Assert.IsType<GraphOrderedIndex<int, int, long>>(ordered.Candidate());
        var inspection = kd.Inspect(CancellationToken.None);
        var keys = tree
            .Enumerate(false, new GraphQueryOptions(), CancellationToken.None)
            .Select(entry => entry.Reference.Key)
            .ToArray();

        // Assert
        Assert.Equal(nodes * 2, flat.Length);
        Assert.Equal(nodes, kd.Count);
        Assert.Equal(nodes, tree.Count);
        Assert.Equal(
            nodes,
            inspection
                .Select(point => point.Node.Key)
                .Distinct()
                .Count());

        Assert.Equal(OrderedOracle(nodes, "all"), array.Select(point => point.Node));
        Assert.Equal(OrderedOracle(nodes, "all"), keys);
        Assert.All(
            inspection,
            point =>
            {
                var offset = point.Node.Key - 1;
                Assert.Equal(offset * 73 % 1021 - 510, point.Coordinates.Span[0]);
                Assert.Equal(offset * 193 % 1031 - 515, point.Coordinates.Span[1]);
                Assert.Equal(point.Coordinates.Span[0], flat[offset * 2]);
                Assert.Equal(point.Coordinates.Span[1], flat[offset * 2 + 1]);
            });
    }

    /// <summary>Rejects meaningless populations and unknown workload operations before discovery.</summary>
    [Theory]
    [InlineData(0, "build")]
    [InlineData(-1, "build")]
    [InlineData(64, "unknown")]
    public void NodeIndexBenchmark_InvalidWorkloadInputs_FailDuringSetup(
        int nodes,
        string operation
    )
    {
        // Arrange
        var spatial = new NodeIndexKdBenchmarks
        {
            Nodes = nodes,
            Operation = operation,
        };

        var ordered = new NodeIndexOrderedBenchmarks
        {
            Nodes = nodes,
            Operation = operation,
        };

        // Act
        var spatialFailure = Record.Exception(spatial.Setup);
        var orderedFailure = Record.Exception(ordered.Setup);

        // Assert
        Assert.IsType<ArgumentException>(spatialFailure, exactMatch: false);
        Assert.IsType<ArgumentException>(orderedFailure, exactMatch: false);
    }

    /// <summary>Qualifies the advertised scale without turning ordinary tests into load or timing gates.</summary>
    [Theory(Explicit = true)]
    [Trait("Lane", "NodeIndexBenchmarkScale")]
    [InlineData("nearest", "find")]
    [InlineData("radius", "range")]
    [InlineData("box", "update")]
    public void Reference_LargeInputs_PreserveBothIndependentOracles(
        string spatialOperation,
        string orderedOperation
    )
    {
        // Arrange
        const int nodes = 100000;
        var spatial = new NodeIndexKdBenchmarks
        {
            Nodes = nodes,
            Operation = spatialOperation,
        };

        var ordered = new NodeIndexOrderedBenchmarks
        {
            Nodes = nodes,
            Operation = orderedOperation,
        };

        spatial.Setup();
        ordered.Setup();

        // Act
        var spatialReference = spatial.Reference();
        var spatialCandidate = spatial.Candidate();
        var orderedReference = ordered.Reference();
        var orderedCandidate = ordered.Candidate();

        // Assert
        Assert.Equal(SpatialOracle(nodes, spatialOperation), Assert.IsType<int[]>(spatialReference));
        Assert.Equal(SpatialOracle(nodes, spatialOperation), Assert.IsType<int[]>(spatialCandidate));
        Assert.Equal(OrderedOracle(nodes, orderedOperation), Assert.IsType<int[]>(orderedReference));
        Assert.Equal(OrderedOracle(nodes, orderedOperation), Assert.IsType<int[]>(orderedCandidate));
    }

    private static int[] SpatialOracle(
        int nodes,
        string operation
    )
    {
        var points = Enumerable
            .Range(0, nodes)
            .Select(index => new
            {
                Key = index + 1,
                X = (long)(index * 73 % 1021 - 510),
                Y = (long)(index * 193 % 1031 - 515),
            })
            .ToArray();

        var ordered = points
            .OrderBy(point => (point.X - 3) * (point.X - 3) + (point.Y + 7) * (point.Y + 7))
            .ThenBy(point => point.Key);

        return operation switch
        {
            "nearest" => ordered
                .Take(16)
                .Select(point => point.Key)

                // WHY: Keep this eager materialization explicit instead of using a spread.
                // ReSharper disable once UseCollectionExpression
                .ToArray(),
            "radius" => ordered
                .Where(point =>
                    (point.X - 3) * (point.X - 3) + (point.Y + 7) * (point.Y + 7) <= 5625)
                .Select(point => point.Key)

                // WHY: Keep this eager materialization explicit instead of using a spread.
                // ReSharper disable once UseCollectionExpression
                .ToArray(),
            "box" => points
                .Where(point => point.X is >= -40 and <= 60 && point.Y is >= -30 and <= 80)
                .Select(point => point.Key)

                // WHY: Keep this eager materialization explicit instead of using a spread.
                // ReSharper disable once UseCollectionExpression
                .ToArray(),
            _ => throw new ArgumentException("The independent spatial oracle received an unknown operation."),
        };
    }

    private static int[] OrderedOracle(
        int nodes,
        string operation
    )
    {
        if (operation is "update")
        {
            return [nodes / 2 + 1];
        }

        var values = Enumerable
            .Range(0, nodes)
            .Select(index => (SortKey: index * 37 % 97, Node: index + 1));

        return values
            .Where(value => operation switch
            {
                "find" => value.SortKey == 42,
                "range" => value.SortKey is >= 20 and <= 30,
                "all" => true,
                _ => throw new ArgumentException("The independent ordered oracle received an unknown operation."),
            })
            .OrderBy(value => value.SortKey)
            .ThenBy(value => value.Node)
            .Select(value => value.Node)

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray();
    }
}
