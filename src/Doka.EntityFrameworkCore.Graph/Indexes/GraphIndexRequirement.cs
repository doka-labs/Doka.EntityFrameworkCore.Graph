namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Separates ordered access paths from whole-tuple identity uniqueness.</summary>
internal sealed record GraphIndexRequirement(
    IConventionEntityType EntityType,
    IReadOnlyList<IConventionProperty> Properties,
    IReadOnlyList<bool> Descending,
    bool IsUnique,
    bool CreateWhenMissing,
    string Purpose
)
{
    /// <summary>Adds one ordered requirement unless the same native tuple and direction already exists.</summary>
    internal static void AddTo(
        List<GraphIndexRequirement> indexes,
        IConventionEntityType entity,
        IReadOnlyList<IConventionProperty> properties,
        ReadOnlyCollection<bool> descending,
        bool unique,
        bool createWhenMissing,
        string purpose
    )
    {
        if (properties.Count == 0)
        {
            return;
        }

        var directions = descending.Count == 0
            ? Array.AsReadOnly(new bool[properties.Count])
            : descending;

        if (indexes.Any(index => index.EntityType == entity
            && index.IsUnique == unique
            && index.Properties.SequenceEqual(properties)
            && index.Descending.SequenceEqual(directions)))
        {
            return;
        }

        indexes.Add(new GraphIndexRequirement(entity, properties, directions, unique, createWhenMissing, purpose));
    }
}

/// <summary>Requires an actual EF principal key; an ordinary unique index does not supply it.</summary>
internal sealed record GraphPrincipalKeyRequirement(
    IConventionEntityType EntityType,
    IReadOnlyList<IConventionProperty> Properties,
    bool CreateWhenMissing,
    bool IsPrimary = false
);

/// <summary>Preserves both complete native tuples of a scoped relationship.</summary>
internal sealed record GraphForeignKeyRequirement(
    IConventionEntityType EntityType,
    IReadOnlyList<IConventionProperty> Properties,
    IConventionEntityType PrincipalEntityType,
    IReadOnlyList<IConventionProperty> PrincipalProperties,
    bool CreateWhenMissing,
    DeleteBehavior DeleteBehavior = DeleteBehavior.Restrict
);

/// <summary>Describes explicitly selected proof storage without initializing its contents.</summary>
internal sealed record GraphPrivateProofRequirement(
    GraphBoundSource? Source,
    GraphPrivateProofDescriptor Storage,
    IReadOnlyList<IConventionProperty> GraphProperties,
    IReadOnlyList<IConventionProperty> OwnerProperties,
    IReadOnlyList<GraphBoundKeyComponent>? GraphComponents = null,
    IReadOnlyList<GraphBoundKeyComponent>? OwnerComponents = null,
    IReadOnlyList<GraphBoundKey>? InstanceGraphFamily = null
);

/// <summary>Constrains the canonical owner kind only when the complete table population is owned.</summary>
internal sealed record GraphOwnerKindCheckRequirement(
    IConventionEntityType EntityType,
    IConventionProperty Property,
    GraphKind Kind,
    string Sql
);

/// <summary>Preserves one total native adjacency predicate from the existing provider policy.</summary>
internal sealed record GraphAdjacencyCheckRequirement(
    IConventionEntityType EntityType,
    IReadOnlyList<IConventionProperty> Properties,
    string Purpose,
    string Sql
);

/// <summary>Keeps semantic endpoint positions separate from native column order and the root kind.</summary>
internal sealed record GraphSimpleOwnerLayout(
    IReadOnlyList<IConventionProperty> First,
    IReadOnlyList<IConventionProperty> Second,
    IConventionProperty Kind,
    bool RequiresLiteralIntegrity = false
);

/// <summary>Records physical integrity that schema metadata alone has not established.</summary>
internal enum GraphSchemaIntegrityObligation
{
    MultiSourceNodeIdentity,
    MultiSourceEdgeIdentity,
    UndirectedSimpleIdentity,
    MultiSourceEndpointIntegrity,
    FilteredSourceIdentity,
    ParticipationEndpointIntegrity,
    NativeAccessPathQualification,
    JoinBackedOwnerIntegrity,
    OwnerKindIntegrity,
    NativeRelationshipIntegrity,
}

/// <summary>Contains transient convention metadata and the distinct obligations to reconcile.</summary>
internal sealed record GraphSchemaPlan(
    GraphBoundDefinition Definition,
    GraphProviderModelFacts ProviderFacts,
    IReadOnlyList<GraphIndexRequirement> Indexes,
    IReadOnlyList<GraphPrincipalKeyRequirement> Keys,
    IReadOnlyList<GraphForeignKeyRequirement> ForeignKeys,
    IReadOnlyList<GraphPrivateProofRequirement> PrivateProofs,
    IReadOnlyList<GraphOwnerKindCheckRequirement> KindChecks,
    IReadOnlyList<GraphSchemaIntegrityObligation> IntegrityObligations,
    IGraphProviderModelPolicy Policy,
    IReadOnlyList<GraphAdjacencyCheckRequirement>? AdjacencyChecks = null
);

/// <summary>Retains native physical suitability separately from EF uniqueness metadata.</summary>
internal sealed record GraphNativeIndexFacts(
    string EntityName,
    string Name,
    bool SupportsLeftPrefix,
    bool HasPrefixLengths,
    bool HasUnsupportedOptions,
    string? Reason
)
{
    public bool IsPrincipalKey { get; init; }
    public IReadOnlyList<string> Properties { get; init; } = [];
    public IReadOnlyList<bool>? Descending { get; init; }
    public IReadOnlyList<int>? PrefixLengths { get; init; }
    public string? Filter { get; init; }
    public bool IsUnique { get; init; }
    public bool FullText { get; init; }
    public bool Spatial { get; init; }
    public bool WithoutOverlaps { get; init; }
}

/// <summary>Captures a standalone fixed address using the provider's configured scalar mapping.</summary>
internal sealed record GraphNativeValueFacts(
    string ColumnType,
    Type ProviderClrType,
    int? MaxLength,
    int? Precision,
    int? Scale,
    bool? Unicode,
    string? Collation,
    ValueConverter? Converter
)
{
    /// <summary>Qualifies a native collation name without parsing a schema-qualified SQL fragment.</summary>
    internal string? CollationSchema { get; init; }

    public bool IsColumnTypeConfigured { get; init; }
    public GraphNativeCharacterSetFacts? CharacterSet { get; init; }
    internal RelationalTypeMapping? Mapping { get; init; }
}

/// <summary>Copies an explicitly qualified native character-set default without a provider annotation bag.</summary>
internal sealed record GraphNativeCharacterSetFacts(
    string AnnotationName,
    string Value
);
