namespace Doka.Graph.Routing.Consumer;

/// <summary>Stores graph-owned edge availability independently of edge existence.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class RoutingLinkWindow
{
    /// <summary>Gets or sets the generated physical row key.</summary>
    public long Id { get; set; }

    /// <summary>Gets or sets the complete owning edge key.</summary>
    public long LinkId { get; set; }

    /// <summary>Gets or sets the inclusive UTC start; null is unbounded.</summary>
    public DateTime? StartUtc { get; set; }

    /// <summary>Gets or sets the exclusive UTC end; null is unbounded.</summary>
    public DateTime? EndUtc { get; set; }
}
