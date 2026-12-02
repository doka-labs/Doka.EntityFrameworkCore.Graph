namespace Doka.Graph.FamilyTree.Consumer;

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
