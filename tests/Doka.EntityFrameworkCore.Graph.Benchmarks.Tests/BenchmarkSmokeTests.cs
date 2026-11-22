namespace Doka.EntityFrameworkCore.Graph.Benchmarks.Tests;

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

    /// <summary>Gets all actual classes rather than a manually maintained subset of the benchmark assembly.</summary>
    public static TheoryData<Type> Workloads => BenchmarkWorkloads.Cases();

    /// <summary>Every selected method produces a successful actual workload result in an isolated .NET 10 Dry
    /// job.</summary>
    /// <param name="type">The real workload whose first declared input tuple is executed.</param>
    [Theory(Explicit = true, DisableParallelization = true)]
    [Trait("Lane", "BenchmarkSmoke")]
    [MemberData(nameof(Workloads))]
    public void Run_EveryWorkload_ExecutesItsRealDryMethods(
        Type type
    )
    {
        // Arrange
        var artifacts = Path.Combine(
            Path.GetTempPath(),
            "doka-graph-benchmark-smoke",
            Guid
                .NewGuid()
                .ToString("N"));

        var prepared = BenchmarkSmokeSelection.DryBenchmarks(type, artifacts);
        var expectedCases = prepared.BenchmarksCases.Length;
        _output.WriteLine("Benchmark smoke artifacts: " + artifacts);

        // Act
        // WHY: This overload consumes the final configuration without another attribute merge.
        var summary = BenchmarkRunner.Run(prepared);

        // Assert
        Assert.True(expectedCases > 0);
        Assert.False(summary.HasCriticalValidationErrors);
        Assert.Equal(expectedCases, summary.Reports.Length);
        Assert.All(
            summary.Reports,
            report =>
            {
                Assert.True(report.Success);
                Assert.NotNull(report.ResultStatistics);
                Assert.NotEmpty(report.GetResultRuns());
            });
    }
}
