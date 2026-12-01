namespace Doka.Graph;

/// <summary>Consumes the existing exact integer rule for native long costs.</summary>
internal readonly struct GraphLongCostArithmetic : IGraphCostArithmetic<long, ExactInteger>
{
    /// <inheritdoc />
    public static ExactInteger Zero => default;

    /// <inheritdoc />
    public static ExactInteger Import(
        long value
    ) => ExactInteger.From(value);

    /// <inheritdoc />
    public static ExactInteger Add(
        ExactInteger left,
        ExactInteger right
    ) => left.Add(right);

    /// <inheritdoc />
    public static ExactInteger Subtract(
        ExactInteger left,
        ExactInteger right
    ) => left.Subtract(right);

    /// <inheritdoc />
    public static int Compare(
        ExactInteger left,
        ExactInteger right
    ) => left.CompareTo(right);

    /// <inheritdoc />
    public static long Project(
        ExactInteger value
    ) => value.ToInt64();

    /// <inheritdoc />
    public static bool TryProject(
        ExactInteger exact,
        out long value
    ) => exact.TryToInt64(out value);
}
