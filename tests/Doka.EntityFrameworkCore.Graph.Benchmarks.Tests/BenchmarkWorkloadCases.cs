namespace Doka.EntityFrameworkCore.Graph.Benchmarks.Tests;

/// <summary>Provides the discovered benchmark workloads as theory data in their declared order.</summary>
internal static class BenchmarkWorkloadCases
{
    internal static TheoryData<Type> Create()
    {
        var cases = new TheoryData<Type>();

        // WHY: Read the indexed workload inventory in its declared order when constructing theory cases.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < BenchmarkWorkloads.Types.Count; index++)
        {
            cases.Add(BenchmarkWorkloads.Types[index]);
        }

        return cases;
    }
}
