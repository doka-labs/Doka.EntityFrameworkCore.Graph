namespace Doka.Graph;

/// <summary>
/// Binds the two actual native cost profiles to exact reference arithmetic without a public numeric plugin.
/// </summary>
internal interface IGraphCostArithmetic<TCost, TExact>
    where TCost : struct
    where TExact : struct
{
    /// <summary>Gets the exact additive identity.</summary>
    static abstract TExact Zero { get; }

    /// <summary>Imports one native value without applying intermediate result limits.</summary>
    static abstract TExact Import(
        TCost value
    );

    /// <summary>Adds exact values without rounding or fixed-width overflow.</summary>
    static abstract TExact Add(
        TExact left,
        TExact right
    );

    /// <summary>Recovers one exact edge difference while composing a reversed immutable suffix.</summary>
    static abstract TExact Subtract(
        TExact left,
        TExact right
    );

    /// <summary>Compares mathematical costs independently of representation.</summary>
    static abstract int Compare(
        TExact left,
        TExact right
    );

    /// <summary>Projects only a selected finite winner to its declared native type.</summary>
    static abstract TCost Project(
        TExact value
    );

    /// <summary>Tests provisional result representability without exceptions or a second numeric rule.</summary>
    static abstract bool TryProject(
        TExact exact,
        out TCost value
    );
}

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

/// <summary>Owns explicit cost-value validation shared by the two weighted references.</summary>
internal static class GraphCostRules
{
    /// <summary>Preserves explicit missing/negative failures instead of erasing an edge or changing solver.</summary>
    internal static TExact Cost<TNodeKey, TEdgeKey, TCost, TExact, TArithmetic>(
        in GraphCostArc<TNodeKey, TEdgeKey, TCost> projection,
        bool requireNonnegative
    )
        where TNodeKey : notnull
        where TEdgeKey : notnull
        where TCost : struct
        where TExact : struct
        where TArithmetic : struct, IGraphCostArithmetic<TCost, TExact> => Cost<TCost, TExact, TArithmetic>(
        projection.HasCost,
        projection.Cost,
        requireNonnegative);

    /// <summary>Validates one effective scalar without requiring a fabricated structural projection.</summary>
    internal static TExact Cost<TCost, TExact, TArithmetic>(

        // WHY: A missing effective scalar is rejected instead of costed.
        // ReSharper disable once ParameterOnlyUsedForPreconditionCheck.Global
        bool hasValue,
        TCost value,
        bool requireNonnegative
    )
        where TCost : struct
        where TExact : struct
        where TArithmetic : struct, IGraphCostArithmetic<TCost, TExact>
    {
        if (!hasValue)
        {
            throw new GraphCostContractException(GraphCostFailureReason.MissingValue);
        }

        // WHY: Read projection, constant mapping and native value validation share the same
        // missing/sign rules without inventing neighbor or original-edge identities.
        var cost = TArithmetic.Import(value);

        return requireNonnegative && TArithmetic.Compare(cost, TArithmetic.Zero) < 0
            ? throw new GraphCostContractException(GraphCostFailureReason.NegativeValue)
            : cost;
    }
}
