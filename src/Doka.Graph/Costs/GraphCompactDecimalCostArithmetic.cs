namespace Doka.Graph;

/// <summary>Binds weighted labels to the shared exact scale rules and checked coefficient promotion.</summary>
internal readonly struct GraphCompactDecimalCostArithmetic : IGraphCostArithmetic<decimal, CompactDecimal>
{
    /// <inheritdoc />
    public static CompactDecimal Zero => default;

    /// <inheritdoc />
    public static CompactDecimal Import(
        decimal value
    ) => CompactDecimal.From(value);

    /// <inheritdoc />
    public static CompactDecimal Add(
        CompactDecimal left,
        CompactDecimal right
    ) => left.Add(right);

    /// <inheritdoc />
    public static CompactDecimal Subtract(
        CompactDecimal left,
        CompactDecimal right
    ) => left.Subtract(right);

    /// <inheritdoc />
    public static int Compare(
        CompactDecimal left,
        CompactDecimal right
    ) => left.CompareTo(right);

    /// <inheritdoc />
    public static decimal Project(
        CompactDecimal value
    ) => value.ToDecimal();

    /// <inheritdoc />
    public static bool TryProject(
        CompactDecimal exact,
        out decimal value
    ) => DecimalCoefficient.TryToDecimal(exact.Coefficient.Value, exact.Scale, out value);
}
