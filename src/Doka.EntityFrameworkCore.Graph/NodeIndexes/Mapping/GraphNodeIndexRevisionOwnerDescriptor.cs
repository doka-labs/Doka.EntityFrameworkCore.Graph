namespace Doka.EntityFrameworkCore.Graph;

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
