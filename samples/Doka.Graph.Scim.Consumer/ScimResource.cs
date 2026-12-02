namespace Doka.Graph.Scim.Consumer;

/// <summary>Stores an authoritative Host resource; graph operations do not implicitly delete it.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class ScimResource
{
    /// <summary>Gets or sets the narrow physical Host identity.</summary>
    public long StorageId { get; set; }

    /// <summary>Gets or sets the owning isolated directory.</summary>
    public Guid DirectoryId { get; set; }

    /// <summary>Gets or sets the declared resource kind.</summary>
    public byte Kind { get; set; }

    /// <summary>Gets or sets the opaque case-exact wire identity.</summary>
    public string Id { get; set; } = string.Empty;

    /// <summary>Gets or sets display data independent of membership identity.</summary>
    public string DisplayName { get; set; } = string.Empty;

    /// <summary>Gets or sets the Host-owned representation revision.</summary>
    public long Revision { get; set; } = 1;
}
