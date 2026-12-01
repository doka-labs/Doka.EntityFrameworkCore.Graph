namespace Doka.EntityFrameworkCore.Graph.Benchmarks;

/// <summary>Measures V13 actual generated-original readback with explicit correlation consumption.</summary>
[MemoryDiagnoser]
[BenchmarkCategory("GeneratedReadback", "V13")]
[GroupBenchmarksBy(BenchmarkLogicalGroupRule.ByCategory)]
public class GeneratedReadbackBenchmarks : NativeBenchmarkCase
{
    private bool Bundled => !IsReference;

    /// <summary>Gets or sets a population crossing the sixteen-receipt native readback boundary.</summary>
    [Params(2, 17)]
    public int Rows { get; set; } = 17;

    private protected override Task VerifyAsync(
        CancellationToken cancellationToken
    ) => VerifyResultAsync(
        Execute,
        2L * Rows,
        cancellationToken
    );

    private protected override void Configure(
        ModelBuilder model
    ) => GraphBenchmarkModel.Configure(model);

    private protected override Task SeedAsync(
        GraphBenchmarkContext host,
        CancellationToken cancellationToken
    ) => GraphBenchmarkModel.SeedAsync(
        host,
        24,
        cancellationToken
    );

    /// <summary>Includes inserts, locator receipts, complete readback, reference consumption and cleanup.</summary>
    [Benchmark(Baseline = true)]
    public Task<long> Reference() => Execute(CancellationToken.None);

    /// <summary>Executes the selected candidate over the same authoritative workload.</summary>
    [Benchmark]
    public Task<long> Candidate() => Execute(CancellationToken.None);

    private Task<long> Execute(
        CancellationToken cancellationToken
    ) => InFrameAsync(
        async (host, callbackCancellationToken) =>
        {
            var writer = host
                .Graph<BenchmarkGraph>()
                .InGraph(7L)
                .Structural()
                .WithQueryOptions(
                    new GraphQueryOptions
                    {
                        Algorithms = GraphComparisonChoices.Mutations(true, Bundled, false),
                    })
                .Mutations();

            var rows = Enumerable
                .Range(0, Rows)
                .Select(index =>
                    new CorrelatedEdgeInput<EdgeInput<long>, string>(
                        index == Rows - 1
                            ? "last"
                            : "same",
                        new EdgeInput<long>(1, 3)));

            long references = 0;
            var receipt = await writer
                .CreateCorrelatedEdges(rows)
                .ExecuteWithReferencesAsync(
                    async (created, innerCancellationToken) =>
                    {
                        references = await created.LongCountAsync(innerCancellationToken);
                    },
                    cancellationToken: callbackCancellationToken);

            return receipt.Created + references;
        },
        cancellationToken
    );
}
