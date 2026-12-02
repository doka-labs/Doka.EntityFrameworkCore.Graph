namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>A flat host node with payload and participation values deliberately outside covering indexes.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class WriterReadNode : INativeHostEntity
{
    /// <summary>Gets or sets the physical principal identity.</summary>
    public long StorageId { get; set; }

    /// <summary>Gets or sets the complete graph scope.</summary>
    public long GraphId { get; set; }

    /// <summary>Gets or sets the canonical public identity within the graph scope.</summary>
    public Guid PublicId { get; set; }

    /// <summary>Gets or sets the host tenant.</summary>
    public long TenantId { get; set; }

    /// <summary>Gets or sets the source-participation value.</summary>
    public bool Enabled { get; set; }

    /// <summary>Gets or sets the normal named soft-delete filter value.</summary>
    public bool Deleted { get; set; }

    /// <summary>Gets or sets a visible optimistic value without automatic generation.</summary>
    public long Version { get; set; }

    /// <summary>Gets or sets an unindexed, noncovered payload used by physical lock controls.</summary>
    public string Payload { get; set; } = string.Empty;

    /// <summary>Gets the actual independently filtered dependent-rule navigation.</summary>
    public List<WriterReadRule> Rules { get; } = [];
}
