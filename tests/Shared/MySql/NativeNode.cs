namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>An ordinary flat host node with a separate physical locator.</summary>
public sealed class NativeNode : INativeHostEntity
{
    /// <summary>Creates a host row and records construction during observed query execution.</summary>
    public NativeNode()
    {
        NativeCommandProbe.ObserveConstruction();
    }

    /// <summary>Gets or sets the host storage locator.</summary>
    public long StorageId { get; set; }

    /// <summary>Gets or sets the complete graph scope.</summary>
    public long GraphId { get; set; }

    /// <summary>Gets or sets the canonical node identity within its graph.</summary>
    public long Id { get; set; }

    /// <summary>Gets or sets the host tenant for native global-filter controls.</summary>
    public long TenantId { get; set; }

    /// <summary>Gets or sets the mapped admission value.</summary>
    public bool Enabled { get; set; }

    /// <summary>Gets or sets an unrelated host payload which direct reads must not materialize.</summary>
    public string? Payload { get; set; }
}
