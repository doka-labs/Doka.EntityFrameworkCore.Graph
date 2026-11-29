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
        var parameters = benchmarkCase.Parameters.Items;

        // WHY: ParameterInstances exposes an ordered indexed list; stop at the first nonrepresentative value.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < parameters.Count; index++)
        {
            var parameter = parameters[index];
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

    /// <summary>Prepares the real attributed cases with no incidental generated-project build deadline.</summary>
    /// <remarks>The returned run owns the discovered parameter instances; transfer it to the BDN runner
    /// or dispose it when inspecting without execution. Do not also dispose the original discovery wrapper.</remarks>
    internal static BenchmarkRunInfo DryBenchmarks(
        Type type,
        string artifactsPath
    ) => DryBenchmarks(type, artifactsPath, DryConfiguration(artifactsPath));

    /// <summary>Preserves the final Dry build policy for a caller-selected finite representative case set.</summary>
    internal static BenchmarkRunInfo DryBenchmarks(
        Type type,
        string artifactsPath,
        ManualConfig requestedConfiguration
    )
    {
        var discovered = BenchmarkConverter.TypeToBenchmarks(
            type,
            requestedConfiguration.WithArtifactsPath(artifactsPath));

        try
        {
            // WHY: BDN merges attribute configs after caller config; a later default can replace infinity.
            // Apply the supported infinite value to the final cases and pass the prepared run directly.
            var configuration = ManualConfig
                .Create(discovered.Config)
                .WithBuildTimeout(Timeout.InfiniteTimeSpan)
                .CreateImmutableConfig();

            var cases = new BenchmarkCase[discovered.BenchmarksCases.Length];

            for (var index = 0; index < cases.Length; index++)
            {
                var original = discovered.BenchmarksCases[index];
                var caseConfiguration = ManualConfig
                    .Create(original.Config)
                    .WithBuildTimeout(Timeout.InfiniteTimeSpan)
                    .CreateImmutableConfig();

                cases[index] = BenchmarkCase.Create(
                    original.Descriptor,
                    original.Job,
                    original.Parameters,
                    caseConfiguration);
            }

            // WHY: Both wrappers would dispose the same parameters. Only the returned owner is transferred.
            return new BenchmarkRunInfo(
                cases,
                discovered.Type,
                configuration,
                discovered.ContainsBenchmarkDeclarations);
        }
        catch
        {
            discovered.Dispose();

            throw;
        }
    }
}
