using BenchmarkDotNet.Characteristics;
using BenchmarkDotNet.Environments;

namespace Doka.EntityFrameworkCore.Graph.Benchmarks.Tests;

/// <summary>Checks actual post-attribute build partitions rather than a superseded caller config.</summary>
public sealed class BenchmarkBuildDeadlineTests
{
    /// <summary>Uses every real workload, including their existing configuration attributes.</summary>
    public static TheoryData<Type> Workloads => BenchmarkWorkloads.Cases();

    /// <summary>Every generated .NET 10 build receives the native infinite Process.WaitForExit value.</summary>
    [Theory]
    [MemberData(nameof(Workloads))]
    public void AttributedDryPartitionsHaveNoIncidentalBuildDeadline(
        Type type
    )
    {
        // Arrange
        using var prepared = BenchmarkSmokeSelection.DryBenchmarks(type, Path.GetTempPath());
        var resolver = new CompositeResolver(EnvironmentResolver.Instance, InfrastructureResolver.Instance);

        // Act
        var partitions = BenchmarkPartitioner.CreateForBuild([prepared], resolver);

        // Assert
        Assert.Equal(Timeout.InfiniteTimeSpan, prepared.Config.BuildTimeout);
        Assert.All(
            prepared.BenchmarksCases,
            benchmark => Assert.Equal(Timeout.InfiniteTimeSpan, benchmark.Config.BuildTimeout));

        Assert.NotEmpty(partitions);
        Assert.All(partitions, partition => Assert.Equal(Timeout.InfiniteTimeSpan, partition.Timeout));
    }
}
