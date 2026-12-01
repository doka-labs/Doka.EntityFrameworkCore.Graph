namespace Doka.Graph.FamilyTree.Consumer;

/// <summary>Supplies an independently scoped family graph instance.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class Family
{
    /// <summary>Gets or sets the Host-assigned family identity.</summary>
    public Guid Id { get; set; }

    /// <summary>Gets or sets the Host display name.</summary>
    public string Name { get; set; } = string.Empty;
}
