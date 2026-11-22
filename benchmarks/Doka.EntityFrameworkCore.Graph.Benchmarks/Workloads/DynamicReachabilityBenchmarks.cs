namespace Doka.EntityFrameworkCore.Graph.Benchmarks;

/// <summary>Measures V18 paper-derived algorithms on deterministic complete update/query streams.</summary>
[MemoryDiagnoser]
[BenchmarkCategory("DynamicCore", "V18")]
[GroupBenchmarksBy(BenchmarkLogicalGroupRule.ByCategory)]
public class DynamicReachabilityBenchmarks
{
    private StudyReachabilityStrategy _strategy;

    /// <summary>Gets or sets the existing study implementation, without a new solver.</summary>
    [Params("TargetedClosure", "Sv", "Sva", "Svc")]
    public string Strategy { get; set; } = "TargetedClosure";

    /// <summary>Gets or sets the deterministic topology, including isolated vertices.</summary>
    [Params("chain", "diamonds", "layers", "scc")]
    public string Shape { get; set; } = "chain";

    /// <summary>Checks the complete stream against the exact retained on-demand reference outside
    /// measurement.</summary>
    [GlobalSetup]
    public void Verify()
    {
        _strategy = Enum.Parse<StudyReachabilityStrategy>(Strategy);
        var expected = Run(StudyReachabilityStrategy.OnDemand);
        var actual = Run(_strategy);

        if (actual != expected)
        {
            throw new InvalidOperationException("The dynamic benchmark stream differs from its exact reference.");
        }
    }

    /// <summary>Builds, queries and maintains the real support trees through reselection and original-specific
    /// deletion.</summary>
    [Benchmark(Baseline = true)]
    public long Reference() => Run(StudyReachabilityStrategy.OnDemand);

    /// <summary>Executes the selected study over the identical complete update stream.</summary>
    [Benchmark]
    public long Candidate() => Run(_strategy);

    private long Run(
        StudyReachabilityStrategy strategy
    )
    {
        var graph = new StudyGraph();

        for (var node = 0; node < 24; node++)
        {
            graph.AddNode(node);
        }

        var originals = DynamicBenchmarkInputs.Edges(Shape, 0);

        foreach (var original in originals)
        {
            graph.Add(original);
        }

        var study = new StudyReachabilityIndex(graph, strategy, [0, 8]);
        var random = new Random(StudyReachabilityIndex.Seed);
        long answer = 0;

        // WHY: More than 64 updates actually exercise SVA/SVC refresh, unlike the short native study profile.
        for (var update = 0; update < 160; update++)
        {
            var edge = new StudyEdge(10_000L + update, random.Next(16), random.Next(16));
            study.Insert(edge);
            answer += study.Reachable(0, 16)
                ? 1
                : 0;

            answer += study.Reached(8, reverse: false)
                .Length;

            study.Delete(edge.Id);
        }

        return answer;
    }
}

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

/// <summary>Shares deterministic topology inputs across pure and actual native V18 benchmarks.</summary>
internal static class DynamicBenchmarkInputs
{
    internal static StudyEdge[] Edges(
        string shape,
        int first
    )
    {
        var edges = new List<StudyEdge>();
        long identity = 1;

        for (var node = first; node < 16; node++)
        {
            edges.Add(new StudyEdge(identity++, node, node + 1));

            if (shape is "diamonds" or "layers"
                && node + 2 <= 16)
            {
                edges.Add(new StudyEdge(identity++, node, node + 2));
            }

            if (shape == "layers"
                && node + 4 <= 16)
            {
                edges.Add(new StudyEdge(identity++, node, node + 4));
            }

            if (shape == "scc")
            {
                edges.Add(new StudyEdge(identity++, node + 1, node));
            }
        }

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        return edges.ToArray();
    }
}
