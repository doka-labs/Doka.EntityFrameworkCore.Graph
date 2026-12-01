namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Stores a node whose public identity may recur in another graph.</summary>
public sealed class FeatureNode
{
    /// <summary>Gets or sets the actual physical locator.</summary>
    public long StorageId { get; set; }

    /// <summary>Gets or sets the tenant.</summary>
    public long Tenant { get; set; }

    /// <summary>Gets or sets the graph.</summary>
    public long Graph { get; set; }

    /// <summary>Gets or sets the canonical identity.</summary>
    public string Id { get; set; } = string.Empty;
}
