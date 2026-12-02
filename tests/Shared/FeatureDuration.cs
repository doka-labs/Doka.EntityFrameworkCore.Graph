namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Stores one named-edge duration section.</summary>
public sealed class FeatureDuration
{
    /// <summary>Gets or sets the physical locator.</summary>
    public long StorageId { get; set; }

    /// <summary>Gets or sets the optional mapped tenant coordinate.</summary>
    public long Tenant { get; set; }

    /// <summary>Gets or sets the optional mapped graph coordinate.</summary>
    public long Graph { get; set; }

    /// <summary>Gets or sets the canonical named edge owner.</summary>
    public string Owner { get; set; } = string.Empty;

    /// <summary>Gets or sets the inclusive section start.</summary>
    public DateTime FromUtc { get; set; }

    /// <summary>Gets or sets the exclusive section end.</summary>
    public DateTime UntilUtc { get; set; }

    /// <summary>Gets or sets the duration profile kind.</summary>
    public GraphDurationSectionKind Kind { get; set; }

    /// <summary>Gets or sets the nonnegative duration.</summary>
    public TimeSpan Duration { get; set; }
}
