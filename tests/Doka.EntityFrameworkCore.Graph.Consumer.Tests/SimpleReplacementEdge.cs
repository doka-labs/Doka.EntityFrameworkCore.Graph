namespace Doka.Graph.Consumer.Tests;

/// <summary>Stores a simple relationship and its ordinary Host payload.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class SimpleReplacementEdge
{
    /// <summary>Gets or sets the complete source node key.</summary>
    public long Source { get; set; }

    /// <summary>Gets or sets the complete target node key.</summary>
    public long Target { get; set; }

    /// <summary>Gets or sets original relationship data, with a database default for plain creation.</summary>
    public string Label { get; set; } = string.Empty;
}
