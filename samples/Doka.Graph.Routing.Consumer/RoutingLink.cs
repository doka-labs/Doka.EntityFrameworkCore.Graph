namespace Doka.Graph.Routing.Consumer;

/// <summary>Stores original directed links and their explicitly selected graph roles.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class RoutingLink
{
    /// <summary>Gets or sets the logical original edge key.</summary>
    public long Id { get; set; }

    /// <summary>Gets or sets the source stop identity.</summary>
    public long Source { get; set; }

    /// <summary>Gets or sets the target stop identity.</summary>
    public long Target { get; set; }

    /// <summary>Gets or sets the retained Host description.</summary>
    public string Label { get; set; } = string.Empty;

    /// <summary>Gets or sets the nonnegative integer cost.</summary>
    public long Cost { get; set; }

    /// <summary>Gets or sets the nonnegative decimal fare.</summary>
    public decimal Fare { get; set; }

    /// <summary>Gets or sets the signed integer balance.</summary>
    public long Balance { get; set; }

    /// <summary>Gets or sets the signed decimal adjustment.</summary>
    public decimal Adjustment { get; set; }

    /// <summary>Gets or sets the optional exact cost; null is not zero.</summary>
    public long? OptionalCost { get; set; }

    /// <summary>Gets or sets the elapsed duration, including zero.</summary>
    public TimeSpan Duration { get; set; }

    /// <summary>Gets or sets the explicit edge traversal availability rule.</summary>
    public GraphEdgeAvailabilityRule AvailabilityRule { get; set; }
}
