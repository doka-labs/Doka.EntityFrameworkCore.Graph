namespace Doka.Graph.Routing.Consumer;

/// <summary>Names routing roles without exposing Host entity layout in graph references.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class RoutingGraph : GraphAccess<long, long, long>
{
    /// <summary>Gets nonnegative integer costs.</summary>
    public static GraphCosts<long> Cost { get; } = GraphCosts.Int64("routing.cost");

    /// <summary>Gets nonnegative decimal fares.</summary>
    public static GraphCosts<decimal> Fare { get; } = GraphCosts.Decimal("routing.fare");

    /// <summary>Gets signed integer balances.</summary>
    public static GraphSignedCosts<long> Balance { get; } = GraphCosts.SignedInt64("routing.balance");

    /// <summary>Gets signed decimal adjustments.</summary>
    public static GraphSignedCosts<decimal> Adjustment { get; } = GraphCosts.SignedDecimal("routing.adjustment");

    /// <summary>Gets optional costs without an inferred replacement value.</summary>
    public static GraphCosts<long> Optional { get; } = GraphCosts.Int64("routing.optional");

    /// <summary>Gets the explicitly mapped seven-unit fallback.</summary>
    public static GraphCosts<long> Fallback { get; } = GraphCosts.Int64("routing.fallback");

    /// <summary>Gets per-edge elapsed durations.</summary>
    public static GraphDurations Fixed { get; } = new("routing.fixed");

    /// <summary>Gets complete constant or affine section profiles, allowing nonFIFO data.</summary>
    public static GraphDurations Profile { get; } = new("routing.profile");
}
