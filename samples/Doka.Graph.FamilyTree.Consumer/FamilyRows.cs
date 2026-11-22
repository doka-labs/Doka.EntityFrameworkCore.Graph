namespace Doka.Graph.FamilyTree.Consumer;

/// <summary>Declares graph access separately from the existing Person entity and its Host lifetime.</summary>
/// <remarks>Family and person IDs are plain Guid values; custom ID wrappers are optional.</remarks>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class FamilyTreeGraph : GraphAccess<Guid, Guid> { }

/// <summary>Supplies an independently scoped family graph instance.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class Family
{
    /// <summary>Gets or sets the Host-assigned family identity.</summary>
    public Guid Id { get; set; }

    /// <summary>Gets or sets the Host display name.</summary>
    public string Name { get; set; } = string.Empty;
}

/// <summary>Represents a Host person without inheritance from GraphAccess or another Graph type.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class Person
{
    /// <summary>Gets or sets the family within which this person participates.</summary>
    public Guid FamilyId { get; set; }

    /// <summary>Gets or sets the Host-assigned person identity local to that family.</summary>
    public Guid Id { get; set; }

    /// <summary>Gets or sets the person's Host display data.</summary>
    public string DisplayName { get; set; } = string.Empty;
}

/// <summary>Stores one direct parent-to-child relation using its complete structural identity.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class Parentage
{
    /// <summary>Gets or sets the family shared by both participating endpoints.</summary>
    public Guid FamilyId { get; set; }

    /// <summary>Gets or sets the parent endpoint.</summary>
    public Guid ParentId { get; set; }

    /// <summary>Gets or sets the child endpoint.</summary>
    public Guid ChildId { get; set; }
}
