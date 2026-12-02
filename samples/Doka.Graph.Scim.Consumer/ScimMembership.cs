namespace Doka.Graph.Scim.Consumer;

/// <summary>Stores one direct subject-to-containing-group relationship.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class ScimMembership
{
    /// <summary>Gets or sets the narrow physical original identity.</summary>
    public long StorageId { get; set; }

    /// <summary>Gets or sets the isolated directory identity.</summary>
    public Guid DirectoryId { get; set; }

    /// <summary>Gets or sets the subject resource kind.</summary>
    public byte SubjectKind { get; set; }

    /// <summary>Gets or sets the original subject wire ID.</summary>
    public string SubjectId { get; set; } = string.Empty;

    /// <summary>Gets or sets the containing Group wire ID.</summary>
    public string GroupId { get; set; } = string.Empty;
}
