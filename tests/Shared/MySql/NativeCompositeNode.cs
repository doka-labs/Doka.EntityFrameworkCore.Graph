namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>A host node with complete composite scope and canonical components.</summary>
public sealed class NativeCompositeNode : INativeHostEntity
{
    /// <summary>Gets or sets the physical host locator.</summary>
    public long StorageId { get; set; }

    /// <summary>Gets or sets the scope tenant.</summary>
    public long Tenant { get; set; }

    /// <summary>Gets or sets the local graph identity.</summary>
    public long Graph { get; set; }

    /// <summary>Gets or sets the canonical kind component.</summary>
    public int Kind { get; set; }

    /// <summary>Gets or sets the canonical bounded string component.</summary>
    public string Local { get; set; } = string.Empty;
}
