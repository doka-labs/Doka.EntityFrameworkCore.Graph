namespace Doka.Graph.Scim.Consumer;

/// <summary>Stores one Host-owned journal entry in the same transaction as the membership change.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class ScimMembershipJournal
{
    /// <summary>Gets or sets the generated journal identity.</summary>
    public long Id { get; set; }

    /// <summary>Gets or sets the operation correlation supplied by the Host.</summary>
    public Guid OperationId { get; set; }

    /// <summary>Gets or sets the isolated directory.</summary>
    public Guid DirectoryId { get; set; }

    /// <summary>Gets or sets the affected resource kind.</summary>
    public byte ResourceKind { get; set; }

    /// <summary>Gets or sets the affected opaque resource ID.</summary>
    public string ResourceId { get; set; } = string.Empty;

    /// <summary>Gets or sets the actual new representation revision.</summary>
    public long Revision { get; set; }
}
