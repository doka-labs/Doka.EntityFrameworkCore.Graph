namespace Doka.EntityFrameworkCore.Graph.Benchmarks;

/// <summary>Measures real Core weighted solvers independently of database qualification and driver IO.</summary>
[MemoryDiagnoser]
[BenchmarkCategory("WeightedCore", "V07", "V08", "V09", "V10")]
[GroupBenchmarksBy(BenchmarkLogicalGroupRule.ByCategory)]
public class CoreWeightedBenchmarks
{
    private CoreCostSource<decimal>? _decimals;
    private CoreCostSource<long>? _integers;
    private GraphCostSearchStrategy _strategy;

    /// <summary>Gets or sets the complete input population.</summary>
    [Params(128, 4096)]
    public int Nodes { get; set; } = 128;

    /// <summary>Gets or sets sparse repeated improvements versus a denser forward relation.</summary>
    [Params("sparse", "dense")]
    public string Density { get; set; } = "sparse";

    /// <summary>Gets or sets the actual exact arithmetic/sign workload.</summary>
    [Params("long", "decimal", "signed-long", "decimal-promotion")]
    public string Domain { get; set; } = "long";

    /// <summary>Gets or sets the existing Core strategy flags; no benchmark reimplements a solver.</summary>
    [Params(
        "IndexedFrontier",
        "Worklist",
        "IntegratedRelevance",
        "CompactArithmetic",
        "CompactArithmetic, IndexedFrontier",
        "CompactArithmetic, Worklist",
        "IntegratedRelevance, Worklist",
        "Bidirectional",
        "IndexedFrontier, Bidirectional")]
    public string Strategy { get; set; } = "IndexedFrontier";

    /// <summary>Builds immutable indexed inputs and validates the exact selected optimum outside measurement.</summary>
    [GlobalSetup]
    public async Task SetupAsync()
    {
        _strategy = Enum.Parse<GraphCostSearchStrategy>(Strategy);

        if (Domain == "decimal-promotion")
        {
            _decimals = new CoreCostSource<decimal>(Nodes, PromotionEdges());
        }
        else if (Domain == "decimal")
        {
            _decimals = new CoreCostSource<decimal>(
                Nodes,
                FanEdges()
                    .Select(edge => new CoreCostEdge<decimal>(edge.Id, edge.Source, edge.Target, edge.Cost / 10m))
                    // WHY: Keep this eager materialization explicit instead of using a spread.
                    // ReSharper disable once UseCollectionExpression
                    .ToArray());
        }
        else
        {
            _integers = new CoreCostSource<long>(Nodes, FanEdges());
        }

        var expected = Domain switch
        {
            "signed-long" => 2m,
            "decimal" => (2m * Nodes + 2) / 10m,
            "decimal-promotion" => 0.0000000000000000000000000001m,
            _ => 2m * Nodes + 2,
        };

        if (await Reference() != expected
            || await Candidate() != expected)
        {
            throw new InvalidOperationException("The Core benchmark fixture produced a different exact optimum.");
        }
    }

    /// <summary>Measures full qualification/relevance, relaxation, frontier/arithmetic and final witness
    /// construction.</summary>
    [Benchmark(Baseline = true)]
    public ValueTask<decimal> Reference() => Execute(GraphCostSearchStrategy.Reference, CancellationToken.None);

    /// <summary>Executes the selected actual solver over the same immutable indexed input.</summary>
    [Benchmark]
    public ValueTask<decimal> Candidate() => Execute(_strategy, CancellationToken.None);

    private async ValueTask<decimal> Execute(
        GraphCostSearchStrategy strategy,
        CancellationToken cancellationToken
    )
    {
        var compact = (strategy & GraphCostSearchStrategy.CompactArithmetic) != 0;

        if (_integers is { } integers)
        {
            if (Domain == "signed-long")
            {
                var result = compact
                    ? await GraphCostTraversal
                        .ForCompactLong(integers, strategy: strategy)
                        .MinimumSignedCostAsync(
                            0,
                            Nodes - 1,
                            direction: GraphTraversalDirection.Forward,
                            options: null,
                            cancellationToken: cancellationToken)
                    : await GraphCostTraversal
                        .ForLong(integers, strategy: strategy)
                        .MinimumSignedCostAsync(
                            0,
                            Nodes - 1,
                            direction: GraphTraversalDirection.Forward,
                            options: null,
                            cancellationToken: cancellationToken);

                return result.Path?.Cost
                    ?? throw new InvalidOperationException("The finite signed benchmark path is missing.");
            }

            var path = compact
                ? await GraphCostTraversal
                    .ForCompactLong(integers, strategy: strategy)
                    .MinimumCostAsync(
                        0,
                        Nodes - 1,
                        direction: GraphTraversalDirection.Forward,
                        options: null,
                        cancellationToken: cancellationToken)
                : await GraphCostTraversal
                    .ForLong(integers, strategy: strategy)
                    .MinimumCostAsync(
                        0,
                        Nodes - 1,
                        direction: GraphTraversalDirection.Forward,
                        options: null,
                        cancellationToken: cancellationToken);

            return path.Path?.Cost ?? throw new InvalidOperationException("The nonnegative benchmark path is missing.");
        }

        var decimals = _decimals ?? throw new InvalidOperationException("The benchmark inputs have not initialized.");

        if (Domain == "decimal-promotion")
        {
            var result = compact
                ? await GraphCostTraversal
                    .ForCompactDecimal(decimals, strategy: strategy)
                    .MinimumSignedCostAsync(
                        0,
                        Nodes - 1,
                        direction: GraphTraversalDirection.Forward,
                        options: null,
                        cancellationToken: cancellationToken)
                : await GraphCostTraversal
                    .ForDecimal(decimals, strategy: strategy)
                    .MinimumSignedCostAsync(
                        0,
                        Nodes - 1,
                        direction: GraphTraversalDirection.Forward,
                        options: null,
                        cancellationToken: cancellationToken);

            return result.Path?.Cost
                ?? throw new InvalidOperationException("The compensated benchmark path is missing.");
        }

        var fraction = compact
            ? await GraphCostTraversal
                .ForCompactDecimal(decimals, strategy: strategy)
                .MinimumCostAsync(
                    0,
                    Nodes - 1,
                    direction: GraphTraversalDirection.Forward,
                    options: null,
                    cancellationToken: cancellationToken)
            : await GraphCostTraversal
                .ForDecimal(decimals, strategy: strategy)
                .MinimumCostAsync(
                    0,
                    Nodes - 1,
                    direction: GraphTraversalDirection.Forward,
                    options: null,
                    cancellationToken: cancellationToken);

        return fraction.Path?.Cost ?? throw new InvalidOperationException("The decimal benchmark path is missing.");
    }

    private CoreCostEdge<long>[] FanEdges()
    {
        var edges = new List<CoreCostEdge<long>>();
        var target = Nodes - 1;
        var factor = Domain == "signed-long"
            ? 1L
            : 3L;

        var identity = 1;
        edges.Add(new CoreCostEdge<long>(identity++, 0, target, 4L * Nodes));

        for (var node = 1; node < target; node++)
        {
            edges.Add(new CoreCostEdge<long>(identity++, 0, node, node));
            edges.Add(new CoreCostEdge<long>(identity++, node, target, factor * Nodes - 2L * node));

            if (Density == "dense")
            {
                for (var offset = 1; offset <= 32 && node + offset < target; offset++)
                {
                    edges.Add(new CoreCostEdge<long>(identity++, node, node + offset, 8L * Nodes));
                }
            }
        }

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        return edges.ToArray();
    }

    private CoreCostEdge<decimal>[] PromotionEdges()
    {
        var edges = new List<CoreCostEdge<decimal>>();
        var identity = 1;
        var target = Nodes - 1;
        edges.Add(new CoreCostEdge<decimal>(identity++, 0, target, 1m));

        for (var node = 1; node + 1 < target; node += 2)
        {
            edges.Add(new CoreCostEdge<decimal>(identity++, 0, node, decimal.MaxValue));
            edges.Add(new CoreCostEdge<decimal>(identity++, node, node + 1, node * 0.0000000000000000000000000001m));
            edges.Add(new CoreCostEdge<decimal>(identity++, node + 1, target, -decimal.MaxValue));

            if (Density == "dense")
            {
                for (var offset = 2; offset <= 64 && node + offset < target; offset += 2)
                {
                    edges.Add(new CoreCostEdge<decimal>(identity++, node, node + offset, 1m));
                }
            }
        }

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        return edges.ToArray();
    }
}

/// <summary>Retains original input facts without implementing any search or arithmetic algorithm.</summary>
internal readonly record struct CoreCostEdge<TCost>(
    int Id,
    int Source,
    int Target,
    TCost Cost
)
    where TCost : struct;

/// <summary>Provides immutable bounded indexed projections to the actual Core engines.</summary>
internal sealed class CoreCostSource<TCost> : IGraphCostReadSource<string, int, int, TCost>
    where TCost : struct, IComparable<TCost>
{
    private readonly CoreCostEdge<TCost>[] _edges;
    private readonly CoreCostEdge<TCost>[][] _incoming;
    private readonly CoreCostEdge<TCost>[][] _outgoing;

    internal CoreCostSource(
        int nodes,
        CoreCostEdge<TCost>[] edges
    )
    {
        _edges = edges;
        var outgoing = new List<CoreCostEdge<TCost>>[nodes];
        var incoming = new List<CoreCostEdge<TCost>>[nodes];

        for (var node = 0; node < nodes; node++)
        {
            outgoing[node] = [];
            incoming[node] = [];
        }

        foreach (var edge in edges)
        {
            outgoing[edge.Source]
                .Add(edge);

            incoming[edge.Target]
                .Add(edge);
        }

        _outgoing = outgoing
            .Select(rows => rows.ToArray())
            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray();

        _incoming = incoming
            .Select(rows => rows.ToArray())
            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray();
    }

    public GraphReference<string> Graph { get; } = new("benchmark.core.weighted");
    public GraphRules Rules { get; } = new(GraphKind.Directed, allowSelfLoops: false, isMultigraph: true);
    public IEqualityComparer<int> NodeComparer => EqualityComparer<int>.Default;
    public IEqualityComparer<int> EdgeComparer => EqualityComparer<int>.Default;

    public ValueTask<GraphNodeInspection<int>> InspectNodeAsync(
        int key,
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    )
    {
        execution.Checkpoint(cancellationToken);

        return ValueTask.FromResult(
            (uint)key < (uint)_outgoing.Length
                ? new GraphNodeInspection<int>(key)
                : default);
    }

    public ValueTask EnsureCostContractAsync(
        int source,
        int target,
        GraphTraversalDirection direction,
        GraphCostQualification qualification,
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    )
    {
        // WHY: Charge each transition and check cancellation before reading its indexed edge value.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < _edges.Length; index++)
        {
            execution.Checkpoint(cancellationToken);
            execution.AcquireTransition();

            if (_edges[index]
                    .Cost
                    .CompareTo(default)
                < 0)
            {
                throw new GraphCostContractException(GraphCostFailureReason.NegativeValue);
            }
        }

        return ValueTask.CompletedTask;
    }

    public ValueTask<IGraphEdgeCursor<int, int>> OpenEdgesAsync(
        int canonicalNode,
        GraphTraversalDirection direction,
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    )
    {
        execution.Checkpoint(cancellationToken);

        return ValueTask.FromResult<IGraphEdgeCursor<int, int>>(
            new StructuralCursor(
                Rows(canonicalNode, direction),
                direction == GraphTraversalDirection.Reverse,
                execution));
    }

    public ValueTask<IGraphCostEdgeCursor<int, int, TCost>> OpenCostEdgesAsync(
        int canonicalNode,
        GraphTraversalDirection direction,
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    )
    {
        execution.Checkpoint(cancellationToken);

        return ValueTask.FromResult<IGraphCostEdgeCursor<int, int, TCost>>(
            new CostCursor(
                Rows(canonicalNode, direction),
                direction == GraphTraversalDirection.Reverse,
                execution));
    }

    private CoreCostEdge<TCost>[] Rows(
        int node,
        GraphTraversalDirection direction
    ) => direction switch
    {
        GraphTraversalDirection.Forward => _outgoing[node],
        GraphTraversalDirection.Reverse => _incoming[node],
        _ => throw new ArgumentOutOfRangeException(nameof(direction)),
    };

    private sealed class StructuralCursor : IGraphEdgeCursor<int, int>
    {
        private readonly GraphExecutionScope _execution;
        private readonly bool _reverse;
        private readonly CoreCostEdge<TCost>[] _rows;
        private bool _disposed;

        private int _position;

        public StructuralCursor(
            CoreCostEdge<TCost>[] rows,
            bool reverse,
            GraphExecutionScope execution
        )
        {
            _rows = rows;
            _reverse = reverse;
            _execution = execution;
        }

        public ValueTask<GraphEdgeBatch<int, int>?> ReadAsync(
            CancellationToken cancellationToken
        )
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _execution.Checkpoint(cancellationToken);

            if (_position == _rows.Length)
            {
                return ValueTask.FromResult<GraphEdgeBatch<int, int>?>(null);
            }

            var end = Math.Min(_rows.Length, _position + 64);
            var batch = new GraphEdgeBatch<int, int>(_execution, end - _position);

            try
            {
                while (_position < end)
                {
                    var edge = _rows[_position++];
                    batch.Append(
                        _reverse
                            ? edge.Source
                            : edge.Target,
                        edge.Id,
                        EdgeKind.Directed,
                        _reverse);
                }

                return ValueTask.FromResult<GraphEdgeBatch<int, int>?>(batch);
            }
            catch (Exception primary)
            {
                GraphReadCleanup.Throw(GraphReadCleanup.Capture(batch, primary));

                throw;
            }
        }

        public ValueTask DisposeAsync()
        {
            _disposed = true;

            return ValueTask.CompletedTask;
        }
    }

    private sealed class CostCursor : IGraphCostEdgeCursor<int, int, TCost>
    {
        private readonly GraphExecutionScope _execution;
        private readonly bool _reverse;
        private readonly CoreCostEdge<TCost>[] _rows;
        private bool _disposed;

        private int _position;

        public CostCursor(
            CoreCostEdge<TCost>[] rows,
            bool reverse,
            GraphExecutionScope execution
        )
        {
            _rows = rows;
            _reverse = reverse;
            _execution = execution;
        }

        public ValueTask<GraphCostEdgeBatch<int, int, TCost>?> ReadAsync(
            CancellationToken cancellationToken
        )
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _execution.Checkpoint(cancellationToken);

            if (_position == _rows.Length)
            {
                return ValueTask.FromResult<GraphCostEdgeBatch<int, int, TCost>?>(null);
            }

            var end = Math.Min(_rows.Length, _position + 64);
            var batch = new GraphCostEdgeBatch<int, int, TCost>(_execution, end - _position);

            try
            {
                while (_position < end)
                {
                    var edge = _rows[_position++];
                    batch.Append(
                        _reverse
                            ? edge.Source
                            : edge.Target,
                        edge.Id,
                        EdgeKind.Directed,
                        edge.Cost,
                        isReversed: _reverse);
                }

                return ValueTask.FromResult<GraphCostEdgeBatch<int, int, TCost>?>(batch);
            }
            catch (Exception primary)
            {
                GraphReadCleanup.Throw(GraphReadCleanup.Capture(batch, primary));

                throw;
            }
        }

        public ValueTask DisposeAsync()
        {
            _disposed = true;

            return ValueTask.CompletedTask;
        }
    }
}
