namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>A host node whose identity is mapped from an explicit private backing field.</summary>
public sealed class NativeFieldNode : INativeHostEntity
{
    private long _identity;

    /// <summary>Gets or sets the physical host locator.</summary>
    public long StorageId { get; set; }

    /// <summary>Gets or sets the complete graph scope.</summary>
    public long GraphId { get; set; }

    /// <summary>Assigns the host field before persistence.</summary>
    public void AssignIdentity(
        long value
    ) => _identity = value;

    /// <summary>Reads the host field for positive fixture verification.</summary>
    public long ReadIdentity() => _identity;
}
