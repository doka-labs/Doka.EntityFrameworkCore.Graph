namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Stores one node-owned time window.</summary>
public sealed class FeatureWindow
{
    /// <summary>Gets or sets the physical locator.</summary>
    public long StorageId { get; set; }

    /// <summary>Gets or sets the optional mapped tenant coordinate.</summary>
    public long Tenant { get; set; }

    /// <summary>Gets or sets the optional mapped graph coordinate.</summary>
    public long Graph { get; set; }

    /// <summary>Gets or sets the canonical node owner.</summary>
    public string Owner { get; set; } = string.Empty;

    /// <summary>Gets or sets the inclusive start.</summary>
    public DateTime FromUtc { get; set; }

    /// <summary>Gets or sets the exclusive end.</summary>
    public DateTime UntilUtc { get; set; }
}
