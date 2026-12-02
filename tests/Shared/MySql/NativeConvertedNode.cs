namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>A node whose canonical value object is stored through a native converter.</summary>
public sealed class NativeConvertedNode : INativeHostEntity
{
    /// <summary>Gets or sets the physical host locator.</summary>
    public long StorageId { get; set; }

    /// <summary>Gets or sets the complete graph identity.</summary>
    public long GraphId { get; set; }

    /// <summary>Gets or sets the canonical converted identity.</summary>
    public NativeCode Id { get; set; }
}
