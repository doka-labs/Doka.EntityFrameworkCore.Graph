namespace Doka.Graph.Consumer.Tests;

/// <summary>Supplies a separate qualified EF query without relying on a local query provider.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class ContractInput
{
    /// <summary>Gets or sets the input row's stable order identity.</summary>
    public long Id { get; set; }

    /// <summary>Gets or sets the caller-supplied named edge identity.</summary>
    public Guid Key { get; set; }

    /// <summary>Gets or sets the requested source.</summary>
    public long Source { get; set; }

    /// <summary>Gets or sets the requested target.</summary>
    public long Target { get; set; }

    /// <summary>Gets or sets explicit creation data.</summary>
    public string Label { get; set; } = string.Empty;

    /// <summary>Gets or sets explicit creation data.</summary>
    public int Weight { get; set; }

    /// <summary>Gets or sets the exact caller correlation.</summary>
    public string Correlation { get; set; } = string.Empty;
}
