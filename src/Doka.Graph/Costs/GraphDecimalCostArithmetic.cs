namespace Doka.Graph;

/// <summary>Consumes the existing exact coefficient/scale rule for native decimal costs.</summary>
internal readonly struct GraphDecimalCostArithmetic : IGraphCostArithmetic<decimal, ExactDecimal>
{
    /// <inheritdoc />
    public static ExactDecimal Zero => default;

    /// <inheritdoc />
    public static ExactDecimal Import(
        decimal value
    ) => ExactDecimal.From(value);

    /// <inheritdoc />
    public static ExactDecimal Add(
        ExactDecimal left,
        ExactDecimal right
    ) => left.Add(right);

    /// <inheritdoc />
    public static ExactDecimal Subtract(
        ExactDecimal left,
        ExactDecimal right
    ) => left.Subtract(right);

    /// <inheritdoc />
    public static int Compare(
        ExactDecimal left,
        ExactDecimal right
    ) => left.CompareTo(right);

    /// <inheritdoc />
    public static decimal Project(
        ExactDecimal value
    ) => value.ToDecimal();

    /// <inheritdoc />
    public static bool TryProject(
        ExactDecimal exact,
        out decimal value
    ) => exact.TryToDecimal(out value);
}
