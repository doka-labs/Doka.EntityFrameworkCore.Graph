namespace Doka.Graph.FamilyTree.Consumer;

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
