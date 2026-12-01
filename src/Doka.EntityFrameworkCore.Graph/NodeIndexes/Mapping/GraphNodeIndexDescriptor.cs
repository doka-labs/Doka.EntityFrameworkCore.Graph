namespace Doka.EntityFrameworkCore.Graph;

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
