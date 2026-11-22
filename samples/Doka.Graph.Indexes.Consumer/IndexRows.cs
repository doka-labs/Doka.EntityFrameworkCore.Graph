namespace Doka.Graph.Indexes.Consumer;

/// <summary>Owns one independent catalog without inheriting any graph base class.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class PointCatalog
{
    /// <summary>Gets or sets the complete graph-instance identity.</summary>
    public long Id { get; set; }
}

/// <summary>Retains authoritative Host coordinates and priority independently of index generations.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class CatalogPoint
{
    /// <summary>Gets or sets the owning graph-instance identity.</summary>
    public long CatalogId { get; set; }

    /// <summary>Gets or sets the point identity within its catalog.</summary>
    public long Id { get; set; }

    /// <summary>Gets or sets the Host display name.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Gets or sets the first Cartesian coordinate.</summary>
    public double X { get; set; }

    /// <summary>Gets or sets the second Cartesian coordinate.</summary>
    public double Y { get; set; }

    /// <summary>Gets or sets an optional priority; null is explicitly ordered before nonnull priorities.</summary>
    public long? Priority { get; set; }

    /// <summary>Gets or sets index membership without changing node existence.</summary>
    public bool Active { get; set; }
}

/// <summary>Binds catalog and point identities independently of the Host entity classes.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class PointCatalogGraph : GraphAccess<long, long> { }
