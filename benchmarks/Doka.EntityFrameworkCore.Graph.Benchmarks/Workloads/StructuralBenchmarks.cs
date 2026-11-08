namespace Doka.EntityFrameworkCore.Graph.Benchmarks;

/// <summary>Measures V05/V06/V11 through complete native requests with matched traversal backends.</summary>
[MemoryDiagnoser]
[BenchmarkCategory("Structural", "V05", "V06", "V11")]
[GroupBenchmarksBy(BenchmarkLogicalGroupRule.ByCategory)]
public class StructuralBenchmarks : NativeBenchmarkCase
{
    /// <summary>Gets or sets the independently selected comparison axis.</summary>
    [Params("discovery", "bidirectional", "prefetch")]
    public string Family { get; set; } = "discovery";

    /// <summary>Gets or sets the qualified native workspace lifetime.</summary>
    [Params(false, true)]
    public bool Installed { get; set; }

    private protected override Task VerifyAsync(
        CancellationToken cancellationToken
    ) => VerifyResultAsync(
        Execute,
        Family == "discovery"
            ? 1
            : 23,
        cancellationToken
    );

    private protected override void Configure(
        ModelBuilder model
    ) => GraphBenchmarkModel.Configure(model, Installed);

    private protected override async Task SeedAsync(
        GraphBenchmarkContext host,
        CancellationToken cancellationToken
    )
    {
        await GraphBenchmarkModel.SeedAsync(host, 64, cancellationToken);

        for (var source = 2; source <= 16; source++)
        {
            await BenchmarkSeed.InsertAsync(
                host,
                "BenchmarkEdges",
                [("Id", 100L + source), ("GraphId", 7L), ("Source", (long)source), ("Target", 32L + source)],
                cancellationToken
            );
        }
    }

    /// <summary>Measures actual discovery worksets or original-preserving Core paths, including cleanup.</summary>
    [Benchmark(Baseline = true)]
    public Task<long> Reference() => Execute(CancellationToken.None);

    /// <summary>Executes the selected candidate over the same authoritative workload.</summary>
    [Benchmark]
    public Task<long> Candidate() => Execute(CancellationToken.None);

    private Task<long> Execute(
        CancellationToken cancellationToken
    ) => InFrameAsync<long>(
        async (host, callbackCancellationToken) =>
        {
            var graph = host
                .Graph<BenchmarkGraph>()
                .InGraph(7L)
                .Structural()
                .WithQueryOptions(
                    new GraphQueryOptions
                    {
                        MaxExaminedTransitions = 1_000_000,
                        Algorithms = GraphComparisonChoices.Structural(
                            IsReference
                                ? "reference"
                                : Family),
                    });

            // WHY: Path requests use Core traversal on both sides, isolating direction/prefetch from
            // the database-frontier backend difference present in ordinary Boolean pair requests.
            if (Family == "discovery")
            {
                return await graph.CanReachAsync(1L, 24L, cancellationToken: callbackCancellationToken)
                    ? 1
                    : 0;
            }

            var path = await graph
                .PathsBetween(1L, 24L)
                .ShortestAsync(cancellationToken: callbackCancellationToken);

            return path.Path?.Count ?? 0;
        },
        cancellationToken
    );
}
