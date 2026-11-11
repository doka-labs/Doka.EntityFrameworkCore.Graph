using BenchmarkDotNet.Filters;
using BenchmarkDotNet.Jobs;

namespace Doka.EntityFrameworkCore.Graph.Benchmarks.Tests;

/// <summary>Runs every real index operation in isolated .NET 10 Dry processes only on explicit request.</summary>
public sealed class NodeIndexBenchmarkSmokeTests
{
    private readonly ITestOutputHelper _output;

    /// <summary>Retains the explicit run's raw BenchmarkDotNet artifact location.</summary>
    /// <param name="output">The ordinary test output owner.</param>
    public NodeIndexBenchmarkSmokeTests(
        ITestOutputHelper output
    )
    {
        _output = output;
    }

    /// <summary>Executes both measured variants of all four logical operations, rather than discovery alone.</summary>
    /// <param name="type">The actual index workload class.</param>
    [Theory(Explicit = true, DisableParallelization = true)]
    [Trait("Lane", "NodeIndexBenchmarkSmoke")]
    [InlineData(typeof(NodeIndexKdBenchmarks))]
    [InlineData(typeof(NodeIndexOrderedBenchmarks))]
    public void EveryIndexOperationExecutesRealDryWork(
        Type type
    )
    {
        // Arrange
        var artifacts = Path.Combine(Path.GetTempPath(),
            "doka-graph-node-index-smoke",
            Guid
                .NewGuid()
                .ToString("N"));

        var config = ManualConfig
            .Create(DefaultConfig.Instance)
            .AddFilter(new ModestIndexInputs())
            .AddJob(Job.Dry.WithRuntime(CoreRuntime.Core10_0));

        var prepared = BenchmarkSmokeSelection.DryBenchmarks(type, artifacts, config);
        var cases = prepared.BenchmarksCases.Length;
        _output.WriteLine("Node-index Dry artifacts: " + artifacts);

        // Act
        // WHY: The prepared-run overload retains the existing final infinite build-timeout policy.
        var summary = BenchmarkRunner.Run(prepared);

        // Assert
        Assert.Equal(8, cases);
        Assert.False(summary.HasCriticalValidationErrors);
        Assert.Equal(cases, summary.Reports.Length);
        Assert.All(summary.Reports,
            report =>
            {
                Assert.True(report.Success);
                Assert.NotNull(report.ResultStatistics);
                Assert.NotEmpty(report.GetResultRuns());
            });
    }

    private sealed class ModestIndexInputs : IFilter
    {
        public bool Predicate(
            BenchmarkCase benchmarkCase
        )
        {
            var parameters = benchmarkCase.Parameters.Items;

            // WHY: Keep all logical operations while excluding the explicitly requested 100,000-point scale.
            // ReSharper disable once ForCanBeConvertedToForeach
            // ReSharper disable once LoopCanBeConvertedToQuery
            for (var index = 0; index < parameters.Count; index++)
            {
                if (parameters[index].Name == nameof(NodeIndexKdBenchmarks.Nodes))
                {
                    return parameters[index].Value is 256;
                }
            }

            return false;
        }
    }
}
