namespace Doka.EntityFrameworkCore.Graph.Benchmarks;

/// <summary>Measures V16/V17 through actual composed existence, page, count and seek terminals.</summary>
[MemoryDiagnoser]
[BenchmarkCategory("Sets", "V16", "V17")]
[GroupBenchmarksBy(BenchmarkLogicalGroupRule.ByCategory)]
public class SetBenchmarks : NativeBenchmarkCase
{
    /// <summary>Gets or sets pair preservation versus qualified common reverse existence.</summary>
    [Params(true, false)]
    public bool ReverseExistential { get; set; } = true;

    /// <summary>Gets or sets direct, shared or indexed operation-local result storage.</summary>
    [Params("shared", "indexed", "direct")]
    public string Basis { get; set; } = "shared";

    /// <summary>Gets or sets the independently measured composed operation family.</summary>
    [Params("existence", "page-count", "seek")]
    public string Operation { get; set; } = "existence";

    private protected override Task VerifyAsync(
        CancellationToken cancellationToken
    ) => VerifyResultAsync(
        Execute,
        true switch
        {
            _ when Operation == "existence" => 12,
            _ when Operation == "page-count" => 26,
            _ => 30,
        },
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

    /// <summary>Includes actual result binding, requested total, position ownership and native disposal.</summary>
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
            var scope = host
                .Graph<BenchmarkGraph>()
                .InGraph(7L)
                .Structural()
                .WithQueryOptions(
                    new GraphQueryOptions
                    {
                        Algorithms = GraphComparisonChoices.Sets(
                            !IsReference && ReverseExistential,
                            !IsReference && Basis != "direct",
                            !IsReference && Basis == "indexed"),
                    });

            if (Operation == "existence")
            {
                var pairs = scope
                    .ConnectionsFrom(node => node.Key <= 12)
                    .Where(pair => pair.Target.Key >= 14);

                var origins = scope
                    .Host(
                        host
                            .Set<BenchmarkNode>()
                            .AsNoTracking())
                    .GraphWhereExists(pairs, (row, pair) => row.Id == pair.Source.Key)
                    .Select(row => row.Id);

                return (await origins.ToListAsync(cancellationToken: callbackCancellationToken)).Count;
            }

            var query = scope
                .Nodes
                .Where(node => node.Key != 3L && node.Key != 6L)
                .Select(node => node.Key);

            var first = await query.ToPageAsync(
                new GraphPageRequest.Offset(0, 4, IncludeCount: true),
                cancellationToken: callbackCancellationToken);

            if (Operation == "page-count")
            {
                return first.Items.Count + first.TotalCount.GetValueOrDefault();
            }

            var next = await query.ToPageAsync(
                new GraphPageRequest.Seek(first.After, SeekDirection.Forward, 4, true),
                cancellationToken: callbackCancellationToken);

            var previous = await query.ToPageAsync(
                new GraphPageRequest.Seek(next.Before, SeekDirection.Backward, 4, true),
                cancellationToken: callbackCancellationToken);

            return next.Items.Count + previous.Items.Count + previous.TotalCount.GetValueOrDefault();
        },
        cancellationToken
    );
}
