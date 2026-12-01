namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Stores a recurrence whose owner supplies an optional graph scope.</summary>
public sealed class FeatureRule
{
    /// <summary>Gets or sets the physical locator.</summary>
    public long StorageId { get; set; }

    /// <summary>Gets or sets the optional mapped tenant coordinate.</summary>
    public long Tenant { get; set; }

    /// <summary>Gets or sets the optional mapped graph coordinate.</summary>
    public long Graph { get; set; }

    /// <summary>Gets or sets the named edge owner.</summary>
    public string Owner { get; set; } = string.Empty;

    /// <summary>Gets or sets the canonical recurrence identity.</summary>
    public long Id { get; set; }

    /// <summary>Gets or sets the first inclusive start.</summary>
    public DateTime FromUtc { get; set; }

    /// <summary>Gets or sets the first exclusive end.</summary>
    public DateTime UntilUtc { get; set; }
}
