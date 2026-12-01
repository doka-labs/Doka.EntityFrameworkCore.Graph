namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>A directed edge with converted canonical endpoint values.</summary>
public sealed class NativeConvertedEdge : INativeHostEntity
{
    /// <summary>Gets or sets the physical host locator.</summary>
    public long StorageId { get; set; }

    /// <summary>Gets or sets the complete graph identity.</summary>
    public long GraphId { get; set; }

    /// <summary>Gets or sets the canonical source.</summary>
    public NativeCode From { get; set; }

    /// <summary>Gets or sets the canonical target.</summary>
    public NativeCode To { get; set; }
}
