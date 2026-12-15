namespace Doka.EntityFrameworkCore.Graph.Tooling.Tests;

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

    /// <summary>Executes both measured variants of all four logical operations of both index workloads, rather
    /// than discovery alone.</summary>
    [Fact(Explicit = true, DisableParallelization = true)]
    public void Run_EveryIndexOperation_ExecutesRealDryWork()
    {
        // Arrange
        var artifacts = Path.Combine(
            Path.GetTempPath(),
            "doka-graph-node-index-smoke",
            Guid
                .NewGuid()
                .ToString("N"));

        Type[] types = [typeof(NodeIndexKdBenchmarks), typeof(NodeIndexOrderedBenchmarks)];
        var prepared = new BenchmarkRunInfo[types.Length];

        for (var index = 0; index < prepared.Length; index++)
        {
            var config = ManualConfig
                .Create(DefaultConfig.Instance)
                .AddFilter(new ModestIndexInputs())
                .AddJob(Job.Dry.WithRuntime(CoreRuntime.Core10_0));

            prepared[index] = BenchmarkSmokeSelection.DryBenchmarks(types[index], artifacts, config);
        }

        var cases = prepared
            .Select(run => run.BenchmarksCases.Length)
            .ToArray();

        _output.WriteLine("Node-index Dry artifacts: " + artifacts);

        // Act
        // WHY: One call builds the generated project once for both workloads. The prepared-run overload retains
        // the existing final infinite build-timeout policy.
        var summaries = BenchmarkRunner.Run(prepared);

        // Assert
        Assert.Equal([8, 8], cases);
        Assert.Empty(BenchmarkSmokeResults.Incomplete(prepared, summaries));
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
