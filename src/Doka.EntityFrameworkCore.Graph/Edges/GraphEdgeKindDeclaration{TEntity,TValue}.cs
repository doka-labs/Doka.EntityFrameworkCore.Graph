namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Checks discriminator value types when the mapping is declared.</summary>
internal sealed class GraphEdgeKindDeclaration<TEntity, TValue> : GraphEdgeKindDeclaration
{
    internal GraphEdgeKindDeclaration(
        Expression<Func<TEntity, TValue>> property,
        TValue directed,
        TValue undirected
    ) : base(
        GraphPropertySelection.Create(property),
        new GraphConstantDeclaration<TValue>(directed),
        new GraphConstantDeclaration<TValue>(undirected)) { }
}
