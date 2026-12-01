namespace Doka.EntityFrameworkCore.Graph.MySql.Coexistence.Tests;

/// <summary>Supplies ordinary scalar host properties to the published NestedSet role builder.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed class CoexistenceTreeNode
{
    /// <summary>Gets or sets the native-generated node key.</summary>
    public long Id { get; set; }

    /// <summary>Gets or sets the complete unscoped tree identity.</summary>
    public Guid TreeId { get; set; }

    /// <summary>Gets or sets the nullable parent key, with null identifying the root.</summary>
    public long? ParentId { get; set; }

    /// <summary>Gets or sets the inclusive left boundary.</summary>
    public long Left { get; set; }

    /// <summary>Gets or sets the inclusive right boundary.</summary>
    public long Right { get; set; }

    /// <summary>Gets or sets the root-relative depth.</summary>
    public int Depth { get; set; }

    /// <summary>Gets or sets the zero-based sibling position.</summary>
    public long Position { get; set; }

    /// <summary>Gets or sets the bounded required strict-order value.</summary>
    public string Name { get; set; } = string.Empty;
}
