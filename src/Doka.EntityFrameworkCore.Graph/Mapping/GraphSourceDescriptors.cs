namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Names the closed set of model roles consumed by schema and operation qualification.</summary>
internal enum GraphRoleKind
{
    SourceFilter,
    EntityProjection,
    DefaultOrder,
    DataAssignment,
    CostRead,
    CostWrite,
    DurationConstant,
    DurationRead,
    DurationWrite,
    MinimumTransfer,
    MaximumWait,
    ValidityStart,
    ValidityEnd,
    ValidityPresence,
    WindowNodeOwner,
    WindowEdgeOwner,
    WindowRuleOwner,
    RecurrenceNodeOwner,
    RecurrenceEdgeOwner,
    RecurrenceRuleKey,
    RecurrenceRead,
    RecurrenceClear,
    DurationEdgeOwner,
    DurationStart,
    DurationEnd,
    DurationKind,
    DurationBase,
    DurationOrigin,
    DurationChange,
    DurationElapsed,
    JourneyAvailabilityRule,
    Version,
    Incarnation,
    EdgeKind,
    NodeIndexCoordinate,
    NodeIndexSortKey,
    NodeIndexMembership,
}

/// <summary>Records requested forms and write semantics; flags never certify current row data.</summary>
[Flags]
internal enum GraphRoleFlags
{
    None = 0,
    Optional = 1,
    Signed = 2,
    Descending = 4,
    RequireFifo = 8,
    Multiple = 16,
    DeleteOnClear = 32,
    ConditionalProjection = 64,
}

// WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
// exchange them as object.
/// <summary>Retains a declared constant with its actual value type.</summary>
internal sealed record GraphConstantValue(
    Type ValueType,
    object? Value
);

/// <summary>Declares a complete private proof table without claiming initialized or coordinated data.</summary>
internal sealed record GraphPrivateProofDescriptor(
    string TableName,
    string? Schema,
    bool Version,
    bool Incarnation
);

/// <summary>Holds a convention property and its native order direction.</summary>
internal sealed record GraphBoundOrder(
    IConventionProperty Property,
    bool Descending
);

/// <summary>Retains a closed role's native tuple during schema reconciliation.</summary>
internal sealed record GraphBoundRole(
    GraphRoleKind Kind,
    IReadOnlyList<IConventionProperty> Properties,
    string? Name = null,
    LambdaExpression? Expression = null,
    GraphBoundSource? RelatedSource = null,
    Type? ValueType = null,
    GraphConstantValue? Constant = null,
    GraphRoleFlags Flags = GraphRoleFlags.None,
    IConventionNavigation? Navigation = null,
    GraphBoundKey? KeyBinding = null
);

/// <summary>Owns transient bindings only until native schema conventions have completed.</summary>
internal sealed class GraphBoundSource
{
    internal GraphBoundSource(
        GraphSourceDeclaration declaration,
        IConventionEntityType entityType,
        string path,
        GraphBoundSource? owner
    )
    {
        Declaration = declaration;
        EntityType = entityType;
        Path = path;
        Owner = owner;
    }

    internal GraphSourceDeclaration Declaration { get; }
    internal IConventionEntityType EntityType { get; }
    internal GraphSourceKind Kind => Declaration.Kind;
    internal bool GraphOwned => Declaration.GraphOwned;
    internal string Path { get; }
    internal GraphBoundSource? Owner { get; }
    internal GraphBoundKey? GraphKey { get; set; }
    internal GraphBoundKey? Key { get; set; }
    internal GraphBoundKey? SourceKey { get; set; }
    internal GraphBoundKey? TargetKey { get; set; }
    internal IConventionProperty? EdgeKind { get; set; }
    internal GraphPrivateProofDescriptor? PrivateProofs { get; set; }
    internal List<GraphBoundOrder> Order { get; } = [];
    internal List<GraphBoundRole> Roles { get; } = [];
}

/// <summary>Preserves an ordered finalized native property.</summary>
internal sealed record GraphOrderDescriptor(
    GraphPropertyDescriptor Property,
    bool Descending
);

/// <summary>Preserves a qualified closed role, expression and explicit presence semantics.</summary>
internal sealed class GraphRoleDescriptor
{
    internal GraphRoleDescriptor(
        GraphRoleKind kind,
        IReadOnlyList<GraphPropertyDescriptor> properties,
        string? name = null,
        LambdaExpression? expression = null,
        string? relatedSource = null,
        Type? valueType = null,
        GraphConstantValue? constant = null,
        GraphRoleFlags flags = GraphRoleFlags.None,
        string? navigationName = null,
        GraphKeyDescriptor? keyBinding = null
    )
    {
        Kind = kind;

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        Properties = Array.AsReadOnly(properties.ToArray());
        Name = name;
        Expression = expression;
        RelatedSource = relatedSource;
        ValueType = valueType;
        Constant = constant;
        Flags = flags;
        NavigationName = navigationName;
        KeyBinding = keyBinding;
    }

    internal GraphRoleKind Kind { get; }
    internal IReadOnlyList<GraphPropertyDescriptor> Properties { get; }
    internal string? Name { get; }
    internal LambdaExpression? Expression { get; }
    internal string? RelatedSource { get; }
    internal Type? ValueType { get; }
    internal GraphConstantValue? Constant { get; }
    internal GraphRoleFlags Flags { get; }
    internal string? NavigationName { get; }
    internal GraphKeyDescriptor? KeyBinding { get; }

    internal GraphRoleDescriptor Rebind(
        IModel model
    ) => new(
        Kind,
        Properties
            .Select(property => property.Rebind(model))
            .ToArray(),
        Name,
        Expression,
        RelatedSource,
        ValueType,
        Constant,
        Flags,
        NavigationName,
        KeyBinding?.Rebind(model));
}

/// <summary>Describes where creation obtains each destination, including required runtime input.</summary>
internal enum GraphCreationValueSource { StructuralRole, FeatureRole, Data, HostDefault, Generated, Required }

/// <summary>Retains insertion facts independently of the declared input's provenance.</summary>
internal sealed record GraphNativeCreationFacts(
    bool HasServerDefault,
    bool IsComputed,
    bool IsServerIdentity,
    PropertySaveBehavior BeforeSaveBehavior
);

/// <summary>Preserves generation/default obligations without supplying an implicit replacement value.</summary>
internal sealed record GraphCreationPropertyDescriptor(
    GraphPropertyDescriptor Property,
    GraphCreationValueSource ValueSource,
    GraphNativeCreationFacts NativeCreation
)
{
    /// <summary>Allows omission when SQL nullability or an actual server producer supplies the destination.</summary>
    internal bool CanOmitForNativeInsert => Property.IsNullable
        || NativeCreation is { HasServerDefault: true } or { IsComputed: true } or { IsServerIdentity: true };

    /// <summary>Allows supplied values only under the retained insertion contract.</summary>
    internal bool CanAssignForNativeInsert => NativeCreation is
        { BeforeSaveBehavior: PropertySaveBehavior.Save, IsComputed: false };

    /// <summary>Requires retained native storage for generated destinations or restricted insertion behavior.</summary>
    internal bool RequiresCapturedNativeStorage => NativeCreation
            is { HasServerDefault: true } or { IsComputed: true } or { IsServerIdentity: true }
        || Property.ValueGenerated is not ValueGenerated.Never
        || NativeCreation is { BeforeSaveBehavior: not PropertySaveBehavior.Save };
}

/// <summary>Owns one immutable source binding; participation and host population retain distinct kinds.</summary>
internal sealed class GraphSourceDescriptor
{
    internal GraphSourceDescriptor(
        string path,
        IEntityType metadata,
        GraphSourceKind kind,
        bool graphOwned,
        string? ownerPath,
        GraphKeyDescriptor? graphKey,
        GraphKeyDescriptor? key,
        GraphKeyDescriptor? sourceKey,
        GraphKeyDescriptor? targetKey,
        GraphPropertyDescriptor? edgeKind,
        IReadOnlyList<GraphOrderDescriptor> order,
        IReadOnlyList<GraphRoleDescriptor> roles,
        GraphPrivateProofDescriptor? privateProofs,
        IReadOnlyList<GraphCreationPropertyDescriptor> creationProperties
    )
    {
        Path = path;
        Metadata = metadata;
        Kind = kind;
        GraphOwned = graphOwned;
        OwnerPath = ownerPath;
        GraphKey = graphKey;
        Key = key;
        SourceKey = sourceKey;
        TargetKey = targetKey;
        EdgeKind = edgeKind;

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        Order = Array.AsReadOnly(order.ToArray());

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        Roles = Array.AsReadOnly(roles.ToArray());
        PrivateProofs = privateProofs;

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        CreationProperties = Array.AsReadOnly(creationProperties.ToArray());
    }

    internal string Path { get; }
    internal IEntityType Metadata { get; }
    internal GraphSourceKind Kind { get; }
    internal bool GraphOwned { get; }
    internal string? OwnerPath { get; }
    internal GraphKeyDescriptor? GraphKey { get; }
    internal GraphKeyDescriptor? Key { get; }
    internal GraphKeyDescriptor? SourceKey { get; }
    internal GraphKeyDescriptor? TargetKey { get; }
    internal GraphPropertyDescriptor? EdgeKind { get; }
    internal IReadOnlyList<GraphOrderDescriptor> Order { get; }
    internal IReadOnlyList<GraphRoleDescriptor> Roles { get; }
    internal GraphPrivateProofDescriptor? PrivateProofs { get; }
    internal IReadOnlyList<GraphCreationPropertyDescriptor> CreationProperties { get; }

    internal GraphSourceDescriptor Rebind(
        IModel model
    ) => new(
        Path,
        model.FindEntityType(Metadata.Name)
        ?? throw new GraphMappingException(GraphMappingFailureReason.InvalidManifest, "A graph source is missing."),
        Kind,
        GraphOwned,
        OwnerPath,
        GraphKey?.Rebind(model),
        Key?.Rebind(model),
        SourceKey?.Rebind(model),
        TargetKey?.Rebind(model),
        EdgeKind?.Rebind(model),
        Order
            .Select(order => order with { Property = order.Property.Rebind(model) })
            .ToArray(),
        Roles
            .Select(role => role.Rebind(model))
            .ToArray(),
        PrivateProofs,
        CreationProperties
            .Select(item => new GraphCreationPropertyDescriptor(
                item.Property.Rebind(model),
                item.ValueSource,
                item.NativeCreation))
            .ToArray());
}
