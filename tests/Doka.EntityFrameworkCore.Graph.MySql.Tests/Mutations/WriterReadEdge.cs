namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>An actual host edge with canonical Guid identity and complete scoped long endpoint relationships.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class WriterReadEdge : INativeHostEntity
{
    /// <summary>Gets or sets the physical original identity.</summary>
    public long StorageId { get; set; }

    /// <summary>Gets or sets the complete graph scope.</summary>
    public long GraphId { get; set; }

    /// <summary>Gets or sets the canonical edge identity.</summary>
    public Guid PublicId { get; set; }

    /// <summary>Gets or sets the physical source FK.</summary>
    public long FromStorageId { get; set; }

    /// <summary>Gets or sets the physical target FK.</summary>
    public long ToStorageId { get; set; }

    /// <summary>Gets or sets the host tenant.</summary>
    public long TenantId { get; set; }

    /// <summary>Gets or sets source participation.</summary>
    public bool Enabled { get; set; }

    /// <summary>Gets or sets the normal soft-delete value.</summary>
    public bool Deleted { get; set; }

    /// <summary>Gets or sets the visible optimistic value.</summary>
    public long Version { get; set; }

    /// <summary>Gets or sets an unindexed payload.</summary>
    public string Payload { get; set; } = string.Empty;

    /// <summary>Gets or sets the actual physical source navigation.</summary>
    public WriterReadNode Source { get; set; } = null!;

    /// <summary>Gets or sets the actual physical target navigation.</summary>
    public WriterReadNode Target { get; set; } = null!;
}
