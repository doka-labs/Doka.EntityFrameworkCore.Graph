namespace Doka.Graph;

/// <summary>Binds weighted labels to checked integer arithmetic with lossless promotion.</summary>
internal readonly struct GraphCompactLongCostArithmetic : IGraphCostArithmetic<long, CompactInteger>
{
    /// <inheritdoc />
    public static CompactInteger Zero => default;

    /// <inheritdoc />
    public static CompactInteger Import(
        long value
    ) => CompactInteger.From(value);

    /// <inheritdoc />
    public static CompactInteger Add(
        CompactInteger left,
        CompactInteger right
    ) => left.Add(right);

    /// <inheritdoc />
    public static CompactInteger Subtract(
        CompactInteger left,
        CompactInteger right
    ) => left.Subtract(right);

    /// <inheritdoc />
    public static int Compare(
        CompactInteger left,
        CompactInteger right
    ) => left.CompareTo(right);

    /// <inheritdoc />
    public static long Project(
        CompactInteger value
    ) => value.ToInt64();

    /// <inheritdoc />
    public static bool TryProject(
        CompactInteger exact,
        out long value
    ) => exact.TryToInt64(out value);
}
