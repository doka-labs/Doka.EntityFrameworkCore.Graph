namespace Doka.EntityFrameworkCore.Graph.Benchmarks;

/// <summary>Measures V06-V11 in complete typed exact native cost searches rather than arithmetic microtests.</summary>
[MemoryDiagnoser]
[BenchmarkCategory(
    "WeightedNative",
    "V06",
    "V07",
    "V08",
    "V09",
    "V10",
    "V11")]
[GroupBenchmarksBy(BenchmarkLogicalGroupRule.ByCategory)]
public class WeightedBenchmarks : NativeBenchmarkCase
{
    private GraphCostSearchStrategy _strategy;

    /// <summary>Gets or sets the actual composable internal search selection.</summary>
    [Params(
        "IndexedFrontier",
        "Worklist",
        "IntegratedRelevance",
        "CompactArithmetic",
        "Bidirectional",
        "CompactArithmetic, IndexedFrontier",
        "IndexedFrontier, Bidirectional")]
    public string Strategy { get; set; } = "IndexedFrontier";

    /// <summary>Gets or sets the complete numeric/relevance workload.</summary>
    [Params("long", "decimal", "signed-long", "signed-cycle", "decimal-promotion")]
    public string Domain { get; set; } = "long";

    /// <summary>Gets or sets bounded raw-source prefetch independently of the cost solver choice.</summary>
    [Params(0, 2)]
    public int PrefetchSources { get; set; }

    private protected override async Task VerifyAsync(
        CancellationToken cancellationToken
    )
    {
        _strategy = IsReference
            ? GraphCostSearchStrategy.Reference
            : Enum.Parse<GraphCostSearchStrategy>(Strategy);

        var expected = Domain switch
        {
            "long" or "decimal" => new CostObservation(GraphSignedCostOutcome.Found, 5m, 1),
            "signed-long" => new CostObservation(GraphSignedCostOutcome.Found, 1m, 1),
            "decimal-promotion" => new CostObservation(
                GraphSignedCostOutcome.Found,
                0.0000000000000000000000000001m,
                3),
            "signed-cycle" => new CostObservation(GraphSignedCostOutcome.NoFiniteMinimum, null, 0),
            _ => throw new InvalidOperationException("The native cost benchmark domain is unknown."),
        };

        var actual = await RunAsync(cancellationToken);

        if (actual != expected)
        {
            throw new InvalidOperationException(
                "The native cost fixture did not preserve its exact cost, outcome and hops.");
        }
    }

    private protected override void Configure(
        ModelBuilder model
    ) => GraphBenchmarkModel.Configure(model);

    private protected override async Task SeedAsync(
        GraphBenchmarkContext host,
        CancellationToken cancellationToken
    )
    {
        await BenchmarkSeed.InsertAsync(host, "BenchmarkInstances", [("Id", 7L)], cancellationToken);

        for (var node = 1; node <= 4; node++)
        {
            await BenchmarkSeed.InsertAsync(
                host,
                "BenchmarkNodes",
                [("Id", (long)node), ("GraphId", 7L)],
                cancellationToken
            );
        }

        (long, long, long, decimal)[] edges = Domain == "decimal-promotion"
            ?
            [
                (1L, 1L, 2L, decimal.MaxValue),
                (2L, 2L, 3L, 0.0000000000000000000000000001m),
                (3L, 3L, 4L, -decimal.MaxValue),
            ]
            :
            [
                (1L, 1L, 2L, 9m),
                (2L, 2L, 4L, 3m),
                (3L, 1L, 4L, 5m),
                (4L, 1L, 3L, 1m),
                (5L, 3L, 3L, 1m),
                (6L, 3L, 2L, 1m),
            ];

        foreach (var row in edges)
        {
            await BenchmarkSeed.InsertAsync(
                host,
                "BenchmarkEdges",
                [
                    ("Id", row.Item1), ("GraphId", 7L), ("Source", row.Item2), ("Target", row.Item3),
                    ("LongCost", (long)Math.Clamp(row.Item4, 0, 20)), ("DecimalCost", Math.Clamp(row.Item4, 0, 20)), (
                        "SignedCost", row.Item1 == 5
                            ? -1L
                            : 1L),
                    ("SignedDecimalCost", row.Item4),
                ],
                cancellationToken
            );
        }
    }

    /// <summary>Includes cost qualification, relevance/cycle proof, exact projection, witness and native
    /// cleanup.</summary>
    [Benchmark(Baseline = true)]
    public Task<decimal> Reference() => Execute(CancellationToken.None);

    /// <summary>Executes the selected candidate over the same authoritative workload.</summary>
    [Benchmark]
    public Task<decimal> Candidate() => Execute(CancellationToken.None);

    private async Task<decimal> Execute(
        CancellationToken cancellationToken
    )
    {
        var result = await RunAsync(cancellationToken);

        return result.Cost ?? (decimal)result.Outcome;
    }

    private Task<CostObservation> RunAsync(
        CancellationToken cancellationToken
    ) => InFrameAsync(
        async (host, callbackCancellationToken) =>
        {
            var graph = host
                .Graph<BenchmarkGraph>()
                .InGraph(7L)
                .Structural()
                .WithQueryOptions(
                    new GraphQueryOptions
                    {
                        Algorithms = GraphComparisonChoices.Costs(_strategy) with
                        {
                            PrefetchSourceCount = PrefetchSources,
                        },
                    });

            if (Domain == "long")
            {
                var result = await graph
                    .WithCosts(GraphBenchmarkModel.LongCost)
                    .PathsBetween(1L, 4L)
                    .MinimumAsync(
                        cancellationToken: callbackCancellationToken);

                return new CostObservation(
                    result.Path is null
                        ? GraphSignedCostOutcome.NoRoute
                        : GraphSignedCostOutcome.Found,
                    result.Path?.Cost,
                    result.Path?.Path.Count ?? 0);
            }

            if (Domain == "decimal")
            {
                var result = await graph
                    .WithCosts(GraphBenchmarkModel.DecimalCost)
                    .PathsBetween(1L, 4L)
                    .MinimumAsync(
                        cancellationToken: callbackCancellationToken);

                return new CostObservation(
                    result.Path is null
                        ? GraphSignedCostOutcome.NoRoute
                        : GraphSignedCostOutcome.Found,
                    result.Path?.Cost,
                    result.Path?.Path.Count ?? 0);
            }

            if (Domain == "decimal-promotion")
            {
                var result = await graph
                    .WithCosts(GraphBenchmarkModel.SignedDecimalCost)
                    .PathsBetween(1L, 4L)
                    .MinimumAsync(
                        cancellationToken: callbackCancellationToken);

                return new CostObservation(
                    result.Path is null
                        ? GraphSignedCostOutcome.NoRoute
                        : GraphSignedCostOutcome.Found,
                    result.Path?.Cost,
                    result.Path?.Path.Count ?? 0);
            }

            var scope = Domain == "signed-cycle"
                ? graph
                : graph.WhereTraversalEdges(edge => edge.Key != 6L);

            var signed = await scope
                .WithCosts(GraphBenchmarkModel.SignedCost)
                .PathsBetween(
                    1L,
                    Domain == "signed-cycle"
                        ? 3L
                        : 4L)
                .MinimumAsync(
                    cancellationToken: callbackCancellationToken);

            return new CostObservation(signed.Outcome, signed.Path?.Cost, signed.Path?.Path.Count ?? 0);
        },
        cancellationToken
    );

    private readonly record struct CostObservation(
        GraphSignedCostOutcome Outcome,
        decimal? Cost,
        int Hops
    );
}
