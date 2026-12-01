namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Stores a window belonging to an actual recurrence.</summary>
public sealed class FeatureExclusion
{
    /// <summary>Gets or sets the physical locator.</summary>
    public long StorageId { get; set; }

    /// <summary>Gets or sets the optional mapped tenant coordinate.</summary>
    public long Tenant { get; set; }

    /// <summary>Gets or sets the optional mapped graph coordinate.</summary>
    public long Graph { get; set; }

    /// <summary>Gets or sets the canonical recurrence owner.</summary>
    public long Rule { get; set; }

    /// <summary>Gets or sets the inclusive start.</summary>
    public DateTime FromUtc { get; set; }

    /// <summary>Gets or sets the exclusive end.</summary>
    public DateTime UntilUtc { get; set; }
}
