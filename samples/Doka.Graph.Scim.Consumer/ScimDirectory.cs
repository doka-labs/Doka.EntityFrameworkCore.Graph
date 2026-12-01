namespace Doka.Graph.Scim.Consumer;

/// <summary>Owns one isolated tenant/source directory independently of its graph definition.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class ScimDirectory
{
    /// <summary>Gets or sets the stable internal directory identity.</summary>
    public Guid Id { get; set; }

    /// <summary>Gets or sets the tenant identity.</summary>
    public string Tenant { get; set; } = string.Empty;

    /// <summary>Gets or sets the source identity within that tenant.</summary>
    public string Source { get; set; } = string.Empty;

    /// <summary>Gets or sets the Host-owned directory lifetime state.</summary>
    public bool IsActive { get; set; } = true;
}
