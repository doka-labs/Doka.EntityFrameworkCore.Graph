namespace Doka.Graph.Scim.Consumer;

/// <summary>Defines the four resource kinds accepted by the example membership schema.</summary>
public static class ScimResourceKinds
{
    /// <summary>Identifies a User resource.</summary>
    public const byte User = 0;

    /// <summary>Identifies a Group resource.</summary>
    public const byte Group = 1;

    /// <summary>Identifies a Device resource.</summary>
    public const byte Device = 2;

    /// <summary>Identifies an EndpointApp resource.</summary>
    public const byte EndpointApp = 3;
}

/// <summary>Preserves the resource kind and opaque case-exact wire identifier.</summary>
/// <param name="Kind">The resource kind within its declared schema.</param>
/// <param name="Id">The original wire ID; no UUID parsing or normalization is performed.</param>
public readonly record struct ScimResourceKey(
    byte Kind,
    string Id
);

/// <summary>Owns one isolated tenant/source directory independently of its graph definition.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class ScimDirectory
{
    /// <summary>Gets or sets the stable internal directory identity.</summary>
    public Guid Id { get; set; }

    /// <summary>Gets or sets the tenant identity.</summary>
    public string Tenant { get; set; } = string.Empty;

    /// <summary>Gets or sets the source identity within that tenant.</summary>
    public string Source { get; set; } = string.Empty;

    /// <summary>Gets or sets the Host-owned directory lifetime state.</summary>
    public bool IsActive { get; set; } = true;
}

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

/// <summary>Exposes one deduplicated groups-view entry, retaining direct membership precedence.</summary>
/// <param name="Value">The original Group wire ID.</param>
/// <param name="Display">The explicitly requested current Host display data.</param>
/// <param name="IsDirect">Whether a direct relationship also exists.</param>
public sealed record ScimGroupMembership(
    string Value,
    string Display,
    bool IsDirect
);

/// <summary>Selects the membership graph without changing Host entity inheritance.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class ScimMembershipGraph : GraphAccess<Guid, ScimResourceKey>;
