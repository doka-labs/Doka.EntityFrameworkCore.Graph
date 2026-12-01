namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>An independent filtered relation used to expose unchanged-node/mutated-dependency schedules.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class WriterReadRule : INativeHostEntity
{
    /// <summary>Gets or sets the physical rule identity.</summary>
    public long StorageId { get; set; }

    /// <summary>Gets or sets the complete graph scope.</summary>
    public long GraphId { get; set; }

    /// <summary>Gets or sets the physical node FK within that scope.</summary>
    public long NodeStorageId { get; set; }

    /// <summary>Gets or sets the host tenant.</summary>
    public long TenantId { get; set; }

    /// <summary>Gets or sets independently mutable eligibility.</summary>
    public bool Enabled { get; set; }

    /// <summary>Gets or sets the normal soft-delete value.</summary>
    public bool Deleted { get; set; }

    /// <summary>Gets or sets the visible optimistic value.</summary>
    public long Version { get; set; }

    /// <summary>Gets or sets an independently mutable unindexed payload.</summary>
    public string Payload { get; set; } = string.Empty;

    /// <summary>Gets or sets the actual scoped physical principal navigation.</summary>
    public WriterReadNode Node { get; set; } = null!;
}
