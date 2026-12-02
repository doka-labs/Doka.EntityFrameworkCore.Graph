namespace Doka.EntityFrameworkCore.Graph;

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
