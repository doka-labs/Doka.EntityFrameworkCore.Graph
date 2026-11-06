namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphQueryExecutor
{
    internal override GraphQueryRelation<TEntity> SelectNodeEntities<TGraphKey, TNodeKey, TEdgeKey, TEntity>(
        GraphSetRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        GraphQueryRelation<NodeReference<TGraphKey, TNodeKey>> nodes
    ) =>
        GraphRelationalEntityProjection.Select<TGraphKey, TNodeKey, TEdgeKey, TEntity>(
            request,
            nodes,
            new MySqlGraphIdentityResolution<TGraphKey, TNodeKey, TEdgeKey>(request).Root,
            singleResultRoot: !request.Binding.Context.Database.IsMariaDb());
}
