namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>A distinct CLR shape permits a real named shared root without introducing an EF hierarchy.</summary>
public sealed class WriterReadNamedNode : INativeHostEntity
{
    /// <summary>Gets or sets the physical identity.</summary>
    public long StorageId { get; init; }

    /// <summary>Gets or sets the complete graph scope.</summary>
    public long GraphId { get; init; }

    /// <summary>Gets or sets the canonical public identity.</summary>
    public Guid PublicId { get; init; }

    /// <summary>Gets or sets the host tenant.</summary>
    public long TenantId { get; init; }

    /// <summary>Gets or sets the source-participation value.</summary>
    public bool Enabled { get; init; }

    /// <summary>Gets or sets the normal soft-delete filter value.</summary>
    public bool Deleted { get; init; }

    /// <summary>Gets or sets the visible optimistic value.</summary>
    public long Version { get; init; }

    /// <summary>Gets or sets an unindexed payload.</summary>
    public string Payload { get; init; } = string.Empty;
}
