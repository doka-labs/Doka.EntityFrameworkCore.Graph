using BenchmarkDotNet.Code;

namespace Doka.EntityFrameworkCore.Graph.Benchmarks;

/// <summary>Selects one declared parameter tuple per real method without replacing the BDN runner.</summary>
internal sealed class BenchmarkSmokeSelection : IFilter
{
    /// <summary>Keeps both sides of a comparison while bounding only its explicit input dimensions.</summary>
    /// <param name="benchmarkCase">The actual BDN method and expanded parameter values.</param>
    /// <returns>True only for the first declared tuple, independently of the method baseline flag.</returns>
    public bool Predicate(
        BenchmarkCase benchmarkCase
    )
    {
        foreach (var parameter in benchmarkCase.Parameters.Items)
        {
            var first = parameter.Definition.Values[0];

            if (first is IParam wrapped)
            {
                first = wrapped.Value;
            }

            if (!Equals(parameter.Value, first))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Uses ordinary BDN configuration and filters; callers still choose jobs and exporters.</summary>
    internal static ManualConfig Configuration() => ManualConfig
        .Create(DefaultConfig.Instance)
        .AddFilter(new BenchmarkSmokeSelection());

    /// <summary>Creates real isolated .NET 10 Dry execution with ordinary validation and raw artifacts.</summary>
    internal static ManualConfig DryConfiguration(
        string artifactsPath
    ) => Configuration()
        .AddJob(Job.Dry.WithRuntime(CoreRuntime.Core10_0))
        .WithArtifactsPath(artifactsPath);
}
