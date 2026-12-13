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

    /// <summary>Gets or sets a paired native scenario, including the chain length for scaled inputs.</summary>
    [ParamsSource(nameof(Cases))]
    public Scenario Input { get; set; } = new() { Domain = "long" };

    private string Domain => Input.Domain;

    /// <summary>Gets the complete original strategy grid and independent public-default scale comparisons.</summary>
    public static IEnumerable<Scenario> Cases
    {
        get
        {
            string[] strategies =
            [
                "IndexedFrontier",
                "Worklist",
                "IntegratedRelevance",
                "CompactArithmetic",
                "Bidirectional",
                "CompactArithmetic, IndexedFrontier",
                "IndexedFrontier, Bidirectional",
            ];

            string[] domains = ["long", "decimal", "signed-long", "signed-cycle", "decimal-promotion"];

            foreach (var strategy in strategies)
            {
                foreach (var domain in domains)
                {
                    var scenario = new Scenario
                    {
                        Domain = domain,
                        Strategy = strategy,
                    };

                    yield return scenario;
                    yield return scenario with { PrefetchSources = 2 };
                }
            }

            // WHY: Do not multiply the scaled public path by unrelated internal comparison flags.
            foreach (var size in new[] { 8, 32, 128 })
            {
                yield return new Scenario
                {
                    Domain = "chain",
                    Size = size,
                };

                yield return new Scenario
                {
                    Domain = "cycle",
                    Size = size,
                };

                yield return new Scenario
                {
                    Domain = "irrelevant",
                    Size = size,
                };

                yield return new Scenario
                {
                    Domain = "hop-tie",
                    Size = size,
                };
            }

            foreach (var size in new[] { 1, 128, 129, 1024 })
            {
                yield return new Scenario
                {
                    Domain = "direct",
                    Size = size,
                };
            }
        }
    }

    private protected override async Task VerifyAsync(
        CancellationToken cancellationToken
    )
    {
        _strategy = IsReference || Input.Size > 0
            ? GraphCostSearchStrategy.Reference
            : Enum.Parse<GraphCostSearchStrategy>(Input.Strategy);

        var expected = Domain switch
        {
            "long" or "decimal" => new CostObservation(GraphSignedCostOutcome.Found, 5m, 1),
            "signed-long" => new CostObservation(GraphSignedCostOutcome.Found, 1m, 1),
            "decimal-promotion" => new CostObservation(
                GraphSignedCostOutcome.Found,
                0.0000000000000000000000000001m,
                3),
            "signed-cycle" or "cycle" => new CostObservation(GraphSignedCostOutcome.NoFiniteMinimum, null, 0),
            "chain" or "irrelevant" => new CostObservation(GraphSignedCostOutcome.Found, Input.Size / 2, Input.Size),
            "hop-tie" => new CostObservation(GraphSignedCostOutcome.Found, Input.Size / 2, 1),
            "direct" => new CostObservation(GraphSignedCostOutcome.Found, 1m, 1),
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

        if (Input.Size > 0)
        {
            await SeedChainAsync(host, cancellationToken);

            return;
        }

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

    private async Task SeedChainAsync(
        GraphBenchmarkContext host,
        CancellationToken cancellationToken
    )
    {
        var target = Input.Size + 1L;
        var last = Domain == "irrelevant"
            ? target + 1
            : target;

        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);

        for (var node = 1L; node <= last; node++)
        {
            await BenchmarkSeed.InsertAsync(
                host,
                "BenchmarkNodes",
                [("Id", node), ("GraphId", 7L)],
                cancellationToken);
        }

        // WHY: Each pair of signed steps costs exactly one. The independent nonnegative role defaults
        // to one on every edge, including the suffix beyond the direct target.
        for (var edge = 1L; edge < target; edge++)
        {
            await AddAsync(
                edge,
                edge,
                edge + 1,
                edge % 2 == 1
                    ? 2L
                    : -1L,
                cancellationToken);
        }

        switch (Domain)
        {
            case "cycle":
                await AddAsync(target, 2, 2, -1, cancellationToken);
                break;
            case "irrelevant":
                await AddAsync(target, 1, last, 1, cancellationToken);
                await AddAsync(target + 1, last, last, -1, cancellationToken);
                break;
            case "hop-tie":
                await AddAsync(target, 1, target, Input.Size / 2, cancellationToken);
                break;
        }

        await transaction.CommitAsync(cancellationToken);

        Task AddAsync(
            long id,
            long source,
            long destination,
            long signedCost,
            CancellationToken operationCancellationToken
        ) => BenchmarkSeed.InsertAsync(
            host,
            "BenchmarkEdges",
            [("Id", id), ("GraphId", 7L), ("Source", source), ("Target", destination), ("SignedCost", signedCost)],
            operationCancellationToken);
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
                .Structural();

            if (IsReference || Input.Size == 0)
            {
                graph = graph.WithQueryOptions(
                    new GraphQueryOptions
                    {
                        Algorithms = GraphComparisonChoices.Costs(_strategy) with
                        {
                            PrefetchSourceCount = Input.PrefetchSources,
                        },
                    });
            }

            if (Domain is "long" or "direct")
            {
                var result = await graph
                    .WithCosts(GraphBenchmarkModel.LongCost)
                    .PathsBetween(
                        1L,
                        Domain == "direct"
                            ? 2L
                            : 4L)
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

            var scope = Domain == "signed-long"
                ? graph.WhereTraversalEdges(edge => edge.Key != 6L)
                : graph;

            var target = Domain switch
            {
                "signed-cycle" => 3L,
                "signed-long" => 4L,
                _ => Input.Size + 1L,
            };

            var signed = await scope
                .WithCosts(GraphBenchmarkModel.SignedCost)
                .PathsBetween(1L, target)
                .MinimumAsync(
                    cancellationToken: callbackCancellationToken);

            return new CostObservation(signed.Outcome, signed.Path?.Cost, signed.Path?.Path.Count ?? 0);
        },
        cancellationToken
    );

    /// <summary>Describes a single input shared by the measured reference and candidate methods.</summary>
    public sealed record Scenario
    {
        /// <summary>Gets the numeric domain or scale topology.</summary>
        public required string Domain { get; init; }

        /// <summary>Gets the strategy selection for the original comparison grid.</summary>
        public string Strategy { get; init; } = "IndexedFrontier";

        /// <summary>Gets the number of sources prefetched in the original comparison grid.</summary>
        public int PrefetchSources { get; init; }

        /// <summary>Gets the chain length before optional cycle or tie edges, or zero for the original grid.</summary>
        public int Size { get; init; }

        /// <inheritdoc />
        public override string ToString() => Size > 0
            ? FormattableString.Invariant($"{Domain}-{Size}")
            : FormattableString.Invariant($"{Domain}-{Strategy}-{PrefetchSources}");
    }

    private readonly record struct CostObservation(
        GraphSignedCostOutcome Outcome,
        decimal? Cost,
        int Hops
    );
}
