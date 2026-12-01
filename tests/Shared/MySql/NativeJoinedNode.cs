namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>A public Guid member with a separate long physical primary key.</summary>
public sealed class NativeJoinedNode : INativeHostEntity
{
    /// <summary>Gets or sets the physical primary key.</summary>
    public long StorageId { get; set; }

    /// <summary>Gets or sets the graph scope.</summary>
    public long GraphId { get; set; }

    /// <summary>Gets or sets the public canonical identity.</summary>
    public Guid PublicId { get; set; }
}
