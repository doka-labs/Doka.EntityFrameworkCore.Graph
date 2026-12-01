namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Queries node references with explicit opt-in Host entity projection.</summary>
/// <typeparam name="TGraphKey">The graph-instance key.</typeparam>
/// <typeparam name="TNodeKey">The complete node key.</typeparam>
[PublicAPI]
public class GraphNodeQuery<TGraphKey, TNodeKey> : GraphQuery<NodeReference<TGraphKey, TNodeKey>>
    where TGraphKey : notnull
    where TNodeKey : notnull
{
    internal GraphNodeQuery(
        GraphQueryPlan<NodeReference<TGraphKey, TNodeKey>> plan,
        GraphNodeEntityProjection<TGraphKey, TNodeKey> entities
    ) : base(plan)
    {
        Entities = entities;
    }

    internal GraphNodeEntityProjection<TGraphKey, TNodeKey> Entities { get; }

    /// <inheritdoc />
    public override GraphNodeQuery<TGraphKey, TNodeKey> Where(
        Expression<Func<NodeReference<TGraphKey, TNodeKey>, bool>> predicate
    )
    {
        var query = base.Where(predicate);

        return new GraphNodeQuery<TGraphKey, TNodeKey>(query.Plan, Entities);
    }

    /// <summary>Selects the explicitly mapped Host entity as no-tracking output.</summary>
    /// <typeparam name="TEntity">The mapped Host entity type.</typeparam>
    /// <returns>The projected description; attaching and saving remain Host responsibilities.</returns>
    public GraphQuery<TEntity> SelectEntities<TEntity>()
        where TEntity : class => new(
        Plan.Map(Entities.Project<TEntity>, Marker("SelectEntities:" + typeof(TEntity).FullName)));
}
