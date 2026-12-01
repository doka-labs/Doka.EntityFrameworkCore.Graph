namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Retains independently captured Graph CHECKs removed by EF's runtime metadata boundary.</summary>
internal sealed class GraphStorageCheckFacts
{
    public GraphStorageCheckFacts(
        string entityName,
        IReadOnlyList<string> sql
    )
    {
        EntityName = entityName;

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        Sql = Array.AsReadOnly(sql.ToArray());
    }

    internal string EntityName { get; }
    internal IReadOnlyList<string> Sql { get; }
}
