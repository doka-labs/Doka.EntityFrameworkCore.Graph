namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Shares the same non-generic native marker metadata across every closed index facade.</summary>
internal static class GraphNodeIndexComparisonMarkers
{
    internal static readonly MethodInfo GreaterThan = typeof(GraphPagingQuery).GetMethod(
            nameof(GraphPagingQuery.NativeGreaterThan),
            BindingFlags.Static | BindingFlags.NonPublic)
        ?? throw new InvalidOperationException("The qualified native comparison marker is missing.");

    internal static readonly MethodInfo LessThan = typeof(GraphPagingQuery).GetMethod(
            "NativeLessThan",
            BindingFlags.Static | BindingFlags.NonPublic)
        ?? throw new InvalidOperationException("The qualified native comparison marker is missing.");
}
