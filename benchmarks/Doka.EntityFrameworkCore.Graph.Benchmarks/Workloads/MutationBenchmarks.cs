using System.Runtime.CompilerServices;

namespace Doka.EntityFrameworkCore.Graph.Benchmarks;

/// <summary>Measures V12 complete input capture, native effects and cleanup across actual source forms.</summary>
[MemoryDiagnoser]
[BenchmarkCategory("MutationInput", "V12")]
[GroupBenchmarksBy(BenchmarkLogicalGroupRule.ByCategory)]
public class MutationInputBenchmarks : NativeBenchmarkCase
{
    private bool Staged => IsReference;

    /// <summary>Gets or sets the real finite source form.</summary>
    [Params("sync", "async", "projection")]
    public string Source { get; set; } = "sync";

    /// <summary>Gets or sets explicit mapped creation data.</summary>
    [Params(false, true)]
    public bool Typed { get; set; }

    /// <summary>Gets or sets a small or spilling complete input population.</summary>
    [Params(2, 129)]
    public int Rows { get; set; } = 2;

    private protected override Task VerifyAsync(
        CancellationToken cancellationToken
    ) => VerifyResultAsync(
        Execute,
        Rows,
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
        132,
        cancellationToken
    );

    /// <summary>Enumerates once through the real bulk mutation owner and rolls back the complete invocation.</summary>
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
            var graph = host
                .Graph<BenchmarkGraph>()
                .InGraph(7L)
                .Structural()
                .WithQueryOptions(
                    new GraphQueryOptions
                    {
                        Algorithms = GraphComparisonChoices.Mutations(Staged, false, false),
                    });

            var writer = graph.Mutations();
            var nodes = host
                .Set<BenchmarkNode>()
                .Where(row => row.Id > 1 && row.Id <= Rows + 1)
                .OrderBy(row => row.Id);

            GraphBulkMutation<GraphCreateBatchReceipt> operation;

            if (Typed)
            {
                var query = nodes.Select(row => new GraphDataInput<EdgeInput<long>, BenchmarkPayload>(
                    new EdgeInput<long>(1, row.Id),
                    GraphValue.Specified<BenchmarkPayload>(new BenchmarkPayload("typed-" + row.Id))));

                var dataWriter = writer.WithData(BenchmarkGraph.Data);

                if (Source == "projection")
                {
                    operation = dataWriter.CreateEdgesFrom(query);
                }
                else
                {
                    var rows = await query.ToArrayAsync(cancellationToken: callbackCancellationToken);
                    operation = Source == "async"
                        ? dataWriter.CreateEdges(Stream(rows, callbackCancellationToken))
                        : dataWriter.CreateEdges(rows);
                }
            }
            else
            {
                var query = nodes.Select(row => new EdgeInput<long>(1, row.Id));

                if (Source == "projection")
                {
                    operation = writer.CreateEdgesFrom(query);
                }
                else
                {
                    var rows = await query.ToArrayAsync(cancellationToken: callbackCancellationToken);
                    operation = Source == "async"
                        ? writer.CreateEdges(Stream(rows, callbackCancellationToken))
                        : writer.CreateEdges(rows);
                }
            }

            return (await operation.ExecuteAsync(cancellationToken: callbackCancellationToken)).Created;
        },
        cancellationToken
    );

    internal static async IAsyncEnumerable<T> Stream<T>(
        IEnumerable<T> rows,
        [EnumeratorCancellation] CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();

        await Task.CompletedTask;

        foreach (var row in rows)
        {
            cancellationToken.ThrowIfCancellationRequested();

            yield return row;
        }
    }
}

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
