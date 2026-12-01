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
