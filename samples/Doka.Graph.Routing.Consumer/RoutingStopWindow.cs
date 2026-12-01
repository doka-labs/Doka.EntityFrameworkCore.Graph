namespace Doka.Graph.Routing.Consumer;

/// <summary>Stores graph-owned stop availability independently of stop existence.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class RoutingStopWindow
{
    /// <summary>Gets or sets the generated physical row key.</summary>
    public long Id { get; set; }

    /// <summary>Gets or sets the complete owning stop key.</summary>
    public long StopId { get; set; }

    /// <summary>Gets or sets the inclusive UTC start; null is unbounded.</summary>
    public DateTime? StartUtc { get; set; }

    /// <summary>Gets or sets the exclusive UTC end; null is unbounded.</summary>
    public DateTime? EndUtc { get; set; }
}
