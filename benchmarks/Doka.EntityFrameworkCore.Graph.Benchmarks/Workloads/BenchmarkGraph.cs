namespace Doka.EntityFrameworkCore.Graph.Benchmarks;

/// <summary>Names the benchmark's explicitly mapped scalar graph.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class BenchmarkGraph : GraphAccess<long, long, long>
{
    /// <summary>Names the benchmark's explicitly mapped creation payload.</summary>
    public static GraphData<BenchmarkPayload> Data { get; } = new("benchmark.payload");
}
