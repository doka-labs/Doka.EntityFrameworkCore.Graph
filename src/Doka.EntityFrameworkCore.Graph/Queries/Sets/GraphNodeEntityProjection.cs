namespace Doka.EntityFrameworkCore.Graph;

internal abstract class GraphNodeEntityProjection<TGraphKey, TNodeKey>
    where TGraphKey : notnull
    where TNodeKey : notnull
{
    internal abstract GraphQueryRelation<TEntity> Project<TEntity>(
        GraphQueryRelation<NodeReference<TGraphKey, TNodeKey>> nodes
    )
        where TEntity : class;
}
