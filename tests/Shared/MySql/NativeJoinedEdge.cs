namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>An existing host relationship using physical long foreign keys.</summary>
public sealed class NativeJoinedEdge : INativeHostEntity
{
    /// <summary>Gets or sets the physical edge locator.</summary>
    public long StorageId { get; set; }

    /// <summary>Gets or sets the graph scope.</summary>
    public long GraphId { get; set; }

    /// <summary>Gets or sets the physical source foreign key.</summary>
    public long FromStorageId { get; set; }

    /// <summary>Gets or sets the physical target foreign key.</summary>
    public long ToStorageId { get; set; }

    /// <summary>Gets or sets the existing source navigation.</summary>
    public NativeJoinedNode Source { get; set; } = null!;

    /// <summary>Gets or sets the existing target navigation.</summary>
    public NativeJoinedNode Target { get; set; } = null!;
}
