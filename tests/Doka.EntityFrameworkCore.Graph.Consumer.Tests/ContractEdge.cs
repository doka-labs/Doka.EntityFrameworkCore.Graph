namespace Doka.Graph.Consumer.Tests;

/// <summary>Keeps physical storage identity separate from the independent logical edge identity.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class ContractEdge
{
    /// <summary>Gets or sets the native generated physical key.</summary>
    public long Id { get; set; }

    /// <summary>Gets or sets the native default-generated logical edge key.</summary>
    public Guid Key { get; set; }

    /// <summary>Gets or sets the original source.</summary>
    public long Source { get; set; }

    /// <summary>Gets or sets the original target.</summary>
    public long Target { get; set; }

    /// <summary>Gets or sets the mapped description.</summary>
    public string Label { get; set; } = string.Empty;

    /// <summary>Gets or sets the mapped numeric value.</summary>
    public int Weight { get; set; }
}
