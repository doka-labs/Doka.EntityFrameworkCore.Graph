namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>A directed edge retaining every canonical endpoint component.</summary>
public sealed class NativeCompositeEdge : INativeHostEntity
{
    /// <summary>Gets or sets the physical host locator.</summary>
    public long StorageId { get; set; }

    /// <summary>Gets or sets the scope tenant.</summary>
    public long Tenant { get; set; }

    /// <summary>Gets or sets the local graph identity.</summary>
    public long Graph { get; set; }

    /// <summary>Gets or sets the source kind.</summary>
    public int FromKind { get; set; }

    /// <summary>Gets or sets the source local component.</summary>
    public string FromLocal { get; set; } = string.Empty;

    /// <summary>Gets or sets the target kind.</summary>
    public int ToKind { get; set; }

    /// <summary>Gets or sets the target local component.</summary>
    public string ToLocal { get; set; } = string.Empty;
}
