namespace Doka.EntityFrameworkCore.Graph.Benchmarks;

/// <summary>Measures V18 actual Doka current-view validation, support maintenance, public writes and
/// rollback.</summary>
[MemoryDiagnoser]
[BenchmarkCategory("DynamicNative", "V18")]
[GroupBenchmarksBy(BenchmarkLogicalGroupRule.ByCategory)]
public class NativeDynamicReachabilityBenchmarks : NativeBenchmarkCase
{
    private StudyReachabilityStrategy _strategy;

    /// <summary>Gets or sets the public native reference or one of the five existing integration profiles.</summary>
    [Params("OnDemand", "TargetedClosure", "Sv", "Sva", "Svc")]
    public string Strategy { get; set; } = "OnDemand";

    /// <summary>Gets or sets a native chain, alternatives, layers or SCC topology.</summary>
    [Params("chain", "diamonds", "layers", "scc")]
    public string Shape { get; set; } = "chain";

    /// <summary>Gets or sets the actual public read/write mix.</summary>
    [Params("read-heavy", "balanced", "write-heavy")]
    public string Mix { get; set; } = "read-heavy";

    private protected override async Task VerifyAsync(
        CancellationToken cancellationToken
    )
    {
        _strategy = Enum.Parse<StudyReachabilityStrategy>(Strategy);
        await VerifyResultAsync(
            Execute,
            1
            + 2
            * (Mix switch
                {
                    "read-heavy" => 4,
                    "balanced" => 2,
                    _ => 1,
                }
                + Mix switch
                {
                    "write-heavy" => 3,
                    "balanced" => 2,
                    _ => 1,
                }),
            cancellationToken);
    }

    private protected override void Configure(
        ModelBuilder model
    )
    {
        if (Engine.StartsWith("postgres", StringComparison.Ordinal)
            || Engine.StartsWith("sqlite", StringComparison.Ordinal))
        {
            throw new NotSupportedException("The retained native V18 study qualifies only MySQL/MariaDB.");
        }

        NativeStudyModel.ConfigureScalar(model);
    }

    private protected override async Task SeedAsync(
        GraphBenchmarkContext host,
        CancellationToken cancellationToken
    )
    {
        await BenchmarkSeed.InsertAsync(host, "NativeGraphs", [("Id", 7L)], cancellationToken);

        for (var node = 1; node <= 24; node++)
        {
            await BenchmarkSeed.InsertAsync(
                host,
                "NativeNodes",
                [("GraphId", 7L), ("Id", node), ("TenantId", 0L), ("Enabled", true)],
                cancellationToken
            );
        }

        var originals = DynamicBenchmarkInputs.Edges(Shape, 1);

        foreach (var edge in originals)
        {
            await BenchmarkSeed.InsertAsync(
                host,
                "NativeEdges",
                [("GraphId", 7L), ("FromId", edge.From), ("ToId", edge.To), ("TenantId", 0L), ("Enabled", true)],
                cancellationToken
            );
        }
    }

    /// <summary>Includes complete native freshness scans on every supported answer rather than isolated support
    /// lookups.</summary>
    [Benchmark(Baseline = true)]
    public Task<long> Reference() => Execute(CancellationToken.None);

    /// <summary>Executes the selected native study with the same public writes and read stream.</summary>
    [Benchmark]
    public Task<long> Candidate() => Execute(CancellationToken.None);

    private async Task<long> Execute(
        CancellationToken cancellationToken
    )
    {
        await using var host = Database.CreateNativeStudyContext();
        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var graph = host
            .Graph<NativeDirectedGraph>()
            .InGraph(7L)
            .Structural();

        var study = IsReference
            ? null
            : new NativeDynamicReachabilityStudy(host, _strategy);

        var reads = Mix switch
        {
            "read-heavy" => 4,
            "balanced" => 2,
            _ => 1,
        };

        var writes = Mix switch
        {
            "write-heavy" => 3,
            "balanced" => 2,
            _ => 1,
        };

        long answers = 0;

        await QueryAsync(1, 16, cancellationToken);

        for (var round = 0; round < 2; round++)
        {
            for (var read = 0; read < reads; read++)
            {
                await QueryAsync(
                    read % 2 == 0
                        ? 1
                        : 8,
                    16,
                    cancellationToken);

                await QueryAsync(1, 24, cancellationToken);
            }

            for (var write = 0; write < writes; write++)
            {
                await graph
                    .Mutations()
                    .AddEdgeAsync(16, 24, cancellationToken: cancellationToken);

                await QueryAsync(1, 24, cancellationToken);
                await graph
                    .Mutations()
                    .Edge(16, 24)
                    .RemoveAsync(cancellationToken: cancellationToken);

                await QueryAsync(1, 24, cancellationToken);
            }
        }

        // WHY: Releasing the owned native frame must finish independently of operation cancellation.
        await transaction.RollbackAsync(CancellationToken.None);

        return answers;

        async Task QueryAsync(
            long source,
            long target,
            CancellationToken localCancellationToken
        )
        {
            var found = study is null
                ? await graph.CanReachAsync(
                    source,
                    target,
                    cancellationToken: localCancellationToken)
                : await study.ReachableAsync(source, target, localCancellationToken);

            answers += found
                ? 1
                : 0;
        }
    }
}
