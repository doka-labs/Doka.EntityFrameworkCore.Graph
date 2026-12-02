namespace Doka.EntityFrameworkCore.Graph.Benchmarks;

/// <summary>Measures V14 selected beginning-pair capture versus old-fact reconstruction through net deltas.</summary>
[MemoryDiagnoser]
[BenchmarkCategory("ReachabilityDelta", "V14")]
[GroupBenchmarksBy(BenchmarkLogicalGroupRule.ByCategory)]
public class DeltaBenchmarks : NativeBenchmarkCase
{
    private bool Reconstruct => !IsReference;

    private protected override Task VerifyAsync(
        CancellationToken cancellationToken
    ) => VerifyResultAsync(
        Execute,
        11,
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
        8,
        cancellationToken
    );

    /// <summary>Includes complete initial/final reachability, real mutations, net-difference consumption and
    /// cleanup.</summary>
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
                        Algorithms = GraphComparisonChoices.Mutations(true, false, Reconstruct),
                    })
                .Mutations();

            var selection = writer
                .ReachabilityDelta()
                .Structural()
                .Targets(node => node.Key != 1L);

            long pairs = 0;
            await writer
                .WithReachabilityDelta(selection)
                .ExecuteAsync(
                    async (group, innerCancellationToken) =>
                    {
                        await group
                            .Edge(2L)
                            .RemoveAsync(innerCancellationToken);

                        await group.AddNamedEdgeAsync(99L, new EdgeInput<long>(1, 8), innerCancellationToken);
                    },
                    async (effects, innerCancellationToken) =>
                    {
                        pairs = await effects.Reachability!.Added.LongCountAsync(innerCancellationToken)
                            + await effects.Reachability.Removed.LongCountAsync(innerCancellationToken);
                    },
                    cancellationToken: callbackCancellationToken);

            return pairs;
        },
        cancellationToken
    );
}
