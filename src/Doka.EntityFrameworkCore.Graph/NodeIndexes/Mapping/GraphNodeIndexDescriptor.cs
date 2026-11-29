namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Retains one qualified source without owning entities or a host context.</summary>
internal sealed record GraphNodeIndexSourceDescriptor(
    string SourcePath,
    LambdaExpression? Membership,
    IReadOnlyList<LambdaExpression> Coordinates,
    GraphKeyDescriptor? SortKey,
    IReadOnlyList<GraphPropertyDescriptor> Properties
)
{
    internal GraphNodeIndexSourceDescriptor Rebind(
        IModel model
    ) => new(
        SourcePath,
        Membership,
        Coordinates,
        SortKey?.Rebind(model),
        Array.AsReadOnly(
            Properties
                .Select(property => property.Rebind(model))

                // WHY: Keep this eager materialization explicit instead of using a spread.
                // ReSharper disable once UseCollectionExpression
                .ToArray()));
}

/// <summary>Describes genuine migration-managed ownership and index-node storage.</summary>
internal sealed record GraphNodeIndexTables(
    string HeaderEntityName,
    string GenerationEntityName,
    string NodeEntityName,
    IReadOnlyList<string> GraphColumns,
    IReadOnlyList<string> NodeKeyColumns,
    IReadOnlyList<string> SortColumns
)
{
    internal IEnumerable<IEntityType> Entities(
        IModel model
    )
    {
        yield return Find(HeaderEntityName);
        yield return Find(GenerationEntityName);
        yield return Find(NodeEntityName);

        IEntityType Find(
            string name
        ) => model.FindEntityType(name)
            ?? throw new GraphMappingException("A mapped node-index storage entity is missing.");
    }
}

/// <summary>Describes transactional freshness metadata independently of persisted index point storage.</summary>
internal sealed record GraphNodeIndexRevisionOwnerDescriptor(
    string EntityName,
    IReadOnlyList<string> GraphColumns
)
{
    internal IEntityType Entity(
        IModel model
    ) => model.FindEntityType(EntityName)
        ?? throw new GraphMappingException("A mapped node-index revision owner is missing.");
}

/// <summary>Owns an immutable named node-index contract independently of any current index generation.</summary>
internal sealed record GraphNodeIndexDescriptor(
    string Name,
    GraphNodeIndexKind Kind,
    GraphNodeIndexStorage Storage,
    GraphNodeIndexVisibility Visibility,
    int Dimensions,
    Type? SortKeyType,
    bool Descending,
    GraphNodeIndexNullOrder NullOrder,
    IReadOnlyList<GraphNodeIndexSourceDescriptor> Sources,
    GraphNodeIndexTables? Tables,
    GraphNodeIndexRevisionOwnerDescriptor? RevisionOwner = null
)
{
    /// <summary>Enumerates owned tables exactly once, including metadata-only synchronous owners.</summary>
    internal IEnumerable<IEntityType> StorageEntities(
        IModel model
    ) => (Tables, RevisionOwner) switch
    {
        ({ } tables, _) => tables.Entities(model),
        (_, { } owner) => [owner.Entity(model)],
        _ => [],
    };

    internal GraphNodeIndexDescriptor Rebind(
        IModel model
    ) => this with
    {
        Sources = Array.AsReadOnly(
            Sources
                .Select(source => source.Rebind(model))

                // WHY: Keep this eager materialization explicit instead of using a spread.
                // ReSharper disable once UseCollectionExpression
                .ToArray()),
    };
}

/// <summary>Holds convention-stage source bindings until native properties have been captured.</summary>
internal sealed record GraphBoundNodeIndexSource(
    GraphBoundSource Source,
    GraphNodeIndexDeclaration Declaration,
    GraphBoundKey? SortKey,
    IReadOnlyList<IConventionProperty> Properties
);

/// <summary>Keeps a named definition and its compatible source contributions together.</summary>
internal sealed class GraphBoundNodeIndex
{
    internal GraphBoundNodeIndex(
        GraphNodeIndexDeclaration declaration,
        IReadOnlyList<GraphBoundNodeIndexSource> sources
    )
    {
        Declaration = declaration;
        Sources = sources;
    }

    internal GraphNodeIndexDeclaration Declaration { get; }
    internal IReadOnlyList<GraphBoundNodeIndexSource> Sources { get; }
    internal GraphNodeIndexTables? Tables { get; set; }
    internal GraphNodeIndexRevisionOwnerDescriptor? RevisionOwner { get; set; }
}
