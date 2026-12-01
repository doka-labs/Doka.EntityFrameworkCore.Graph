namespace Doka.Graph.Routing.Consumer;

/// <summary>Keeps Host stop data independent of typed graph references.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class RoutingStop
{
    /// <summary>Gets or sets the complete stop identity.</summary>
    public long Id { get; set; }

    /// <summary>Gets or sets the Host display name.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Gets or sets the required minimum transfer time.</summary>
    public TimeSpan MinimumTransfer { get; set; }

    /// <summary>Gets or sets the optional per-visit stay limit.</summary>
    public TimeSpan? MaximumWait { get; set; }
}
