namespace Doka.EntityFrameworkCore.Graph;

internal abstract partial class GraphRelationalEfQueryExecutor
{
    internal override GraphQueryRelation<TEntity> SelectNodeEntities<TGraphKey, TNodeKey, TEdgeKey, TEntity>(
        GraphSetRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        GraphQueryRelation<NodeReference<TGraphKey, TNodeKey>> nodes
    ) =>
        GraphRelationalEntityProjection.Select<TGraphKey, TNodeKey, TEdgeKey, TEntity>(
            request,
            nodes,
            new GraphRelationalIdentityResolution<TGraphKey, TNodeKey, TEdgeKey>(request).Root);
}
