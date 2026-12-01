namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Uses one source identity rule for main and nested declarations.</summary>
internal static class GraphSourceSelection
{
    internal static GraphSourceDeclaration Get(
        List<GraphSourceDeclaration> sources,
        Type entityType,
        GraphSourceKind kind,
        string? entityTypeName = null
    )
    {
        var existing = sources.Find(item => item.EntityType == entityType
            && item.Kind == kind
            && string.Equals(item.EntityTypeName, entityTypeName, StringComparison.Ordinal));

        if (existing is not null)
        {
            return existing;
        }

        var source = new GraphSourceDeclaration(entityType, kind, entityTypeName);
        sources.Add(source);

        return source;
    }
}
