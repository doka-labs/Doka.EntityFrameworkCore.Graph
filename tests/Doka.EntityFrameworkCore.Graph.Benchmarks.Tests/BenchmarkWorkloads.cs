namespace Doka.EntityFrameworkCore.Graph.Benchmarks.Tests;

// WHY: The tooling tests link this file and read only Types; theory data lives in BenchmarkWorkloadCases, which only
// this project compiles, so the linked copy declares no member its project leaves unused.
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
}
