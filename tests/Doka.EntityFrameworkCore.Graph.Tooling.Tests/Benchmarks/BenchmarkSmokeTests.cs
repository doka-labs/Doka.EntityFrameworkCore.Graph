namespace Doka.EntityFrameworkCore.Graph.Tooling.Tests;

/// <summary>Executes actual generated-process Dry jobs separately from ordinary functional tests.</summary>
public sealed class BenchmarkSmokeTests
{
    private readonly ITestOutputHelper _output;

    /// <summary>Retains raw artifact locations for the explicitly selected smoke execution.</summary>
    /// <param name="output">The test's ordinary output owner.</param>
    public BenchmarkSmokeTests(
        ITestOutputHelper output
    )
    {
        _output = output;
    }

    /// <summary>Every selected method of every workload produces a successful actual result in an isolated
    /// .NET 10 Dry job.</summary>
    [Fact(Explicit = true, DisableParallelization = true)]
    public void Run_EveryWorkload_ExecutesItsRealDryMethods()
    {
        // Arrange
        var artifacts = Path.Combine(
            Path.GetTempPath(),
            "doka-graph-benchmark-smoke",
            Guid
                .NewGuid()
                .ToString("N"));

        // WHY: All actual classes rather than a manually maintained subset of the benchmark assembly.
        var types = BenchmarkWorkloads.Types;
        var prepared = new BenchmarkRunInfo[types.Count];

        for (var index = 0; index < prepared.Length; index++)
        {
            prepared[index] = BenchmarkSmokeSelection.DryBenchmarks(types[index], artifacts);
        }

        _output.WriteLine("Benchmark smoke artifacts: " + artifacts);

        // Act
        // WHY: One call builds the generated project once for all workloads. A call per workload built it once per
        // workload, and that build was nearly all of each call's time: 22.6 of 23.65 seconds for the k-d index
        // workload, whose eight Dry benchmarks ran in 1.04 seconds. The overload also consumes each final
        // configuration without another attribute merge.
        var summaries = BenchmarkRunner.Run(prepared);

        // Assert
        Assert.Empty(BenchmarkSmokeResults.Incomplete(prepared, summaries));
    }
}
