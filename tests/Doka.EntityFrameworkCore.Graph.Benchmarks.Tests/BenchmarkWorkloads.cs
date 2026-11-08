namespace Doka.EntityFrameworkCore.Graph.Benchmarks.Tests;

/// <summary>Discovers actual executable workload declarations without starting their native setup.</summary>
internal static class BenchmarkWorkloads
{
    internal static IReadOnlyList<Type> Types { get; } = typeof(Program)
        .Assembly
        .GetTypes()
        .Where(type => type
            .GetMethods()
            .Any(method => method.IsDefined(typeof(BenchmarkAttribute))))
        .OrderBy(type => type.FullName, StringComparer.Ordinal)
        .ToArray();

    internal static TheoryData<Type> Cases()
    {
        var cases = new TheoryData<Type>();

        // WHY: Read the indexed workload inventory in its declared order when constructing theory cases.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < Types.Count; index++)
        {
            cases.Add(Types[index]);
        }

        return cases;
    }
}
