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
        List<CoreCostEdge<long>> edges = [];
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
        List<CoreCostEdge<decimal>> edges = [];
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
