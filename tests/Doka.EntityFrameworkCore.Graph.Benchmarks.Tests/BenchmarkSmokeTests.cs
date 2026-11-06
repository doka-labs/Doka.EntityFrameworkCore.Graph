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
    [Theory(Explicit = true)]
    [Trait("Lane", "BenchmarkSmoke")]
    [MemberData(nameof(Workloads))]
    public void EveryWorkloadExecutesItsRealDryMethods(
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

        var configuration = BenchmarkSmokeSelection.DryConfiguration(artifacts);
        using var discovery = BenchmarkConverter.TypeToBenchmarks(type, configuration);
        _output.WriteLine("Benchmark smoke artifacts: " + artifacts);

        // Act
        var summary = BenchmarkRunner.Run(type, configuration);

        // Assert
        Assert.NotEmpty(discovery.BenchmarksCases);
        Assert.False(summary.HasCriticalValidationErrors);
        Assert.Equal(discovery.BenchmarksCases.Length, summary.Reports.Length);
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
