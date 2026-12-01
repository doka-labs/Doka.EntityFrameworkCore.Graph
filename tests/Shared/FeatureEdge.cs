namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Stores a named edge with independently scoped identity.</summary>
public sealed class FeatureEdge
{
    /// <summary>Gets or sets the physical locator.</summary>
    public long StorageId { get; set; }

    /// <summary>Gets or sets the tenant.</summary>
    public long Tenant { get; set; }

    /// <summary>Gets or sets the graph.</summary>
    public long Graph { get; set; }

    /// <summary>Gets or sets the named edge identity.</summary>
    public string Id { get; set; } = string.Empty;

    /// <summary>Gets or sets the source.</summary>
    public string From { get; set; } = string.Empty;

    /// <summary>Gets or sets the target.</summary>
    public string To { get; set; } = string.Empty;
}
