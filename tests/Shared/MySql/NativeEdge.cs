namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>An ordinary directed host edge, retaining its own physical locator.</summary>
public sealed class NativeEdge : INativeHostEntity
{
    /// <summary>Creates a host row and records construction during observed query execution.</summary>
    public NativeEdge()
    {
        NativeCommandProbe.ObserveConstruction();
    }

    /// <summary>Gets or sets the unique host locator.</summary>
    public long StorageId { get; set; }

    /// <summary>Gets or sets the complete graph scope.</summary>
    public long GraphId { get; set; }

    /// <summary>Gets or sets the source node identity.</summary>
    public long FromId { get; set; }

    /// <summary>Gets or sets the target node identity.</summary>
    public long ToId { get; set; }

    /// <summary>Gets or sets the host tenant for native global-filter controls.</summary>
    public long TenantId { get; set; }

    /// <summary>Gets or sets the mapped admission value.</summary>
    public bool Enabled { get; set; }

    /// <summary>Gets or sets an unrelated host payload which direct reads must not materialize.</summary>
    public string? Payload { get; set; }
}
