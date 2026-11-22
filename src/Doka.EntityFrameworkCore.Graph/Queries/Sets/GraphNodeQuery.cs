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
        where TEntity : class
        => new(Plan.Map(Entities.Project<TEntity>, Marker("SelectEntities:" + typeof(TEntity).FullName)));
}

internal abstract class GraphNodeEntityProjection<TGraphKey, TNodeKey>
    where TGraphKey : notnull
    where TNodeKey : notnull
{
    internal abstract GraphQueryRelation<TEntity> Project<TEntity>(
        GraphQueryRelation<NodeReference<TGraphKey, TNodeKey>> nodes
    )
        where TEntity : class;
}

/// <summary>Describes the distinct reached-node set with an explicit anchor-inclusion choice.</summary>
/// <typeparam name="TGraphKey">The graph-instance key.</typeparam>
/// <typeparam name="TNodeKey">The complete node key.</typeparam>
[PublicAPI]
public sealed class GraphReachableQuery<TGraphKey, TNodeKey> : GraphNodeQuery<TGraphKey, TNodeKey>
    where TGraphKey : notnull
    where TNodeKey : notnull
{
    private readonly Func<GraphQuery<GraphConnection<TGraphKey, TNodeKey>>> _connections;
    private readonly Func<bool, GraphReachableQuery<TGraphKey, TNodeKey>> _include;

    internal GraphReachableQuery(
        GraphQueryPlan<NodeReference<TGraphKey, TNodeKey>> plan,
        GraphNodeEntityProjection<TGraphKey, TNodeKey> entities,
        Func<bool, GraphReachableQuery<TGraphKey, TNodeKey>> include,
        Func<GraphQuery<GraphConnection<TGraphKey, TNodeKey>>> connections
    ) : base(plan, entities)
    {
        _include = include;
        _connections = connections;
    }

    /// <inheritdoc />
    public override GraphReachableQuery<TGraphKey, TNodeKey> Where(
        Expression<Func<NodeReference<TGraphKey, TNodeKey>, bool>> predicate
    )
    {
        ArgumentNullException.ThrowIfNull(predicate);
        var filtered = base.Where(predicate);
        var parameter = Expression.Parameter(typeof(GraphConnection<TGraphKey, TNodeKey>), "connection");
        var node = Expression.Property(parameter, nameof(GraphConnection<TGraphKey, TNodeKey>.Node));
        var filter = Expression.Lambda<Func<GraphConnection<TGraphKey, TNodeKey>, bool>>(
            GraphQueryExpression.Replace(predicate.Body, predicate.Parameters[0], node),
            parameter);

        return new GraphReachableQuery<TGraphKey, TNodeKey>(
            filtered.Plan,
            Entities,
            include => _include(include)
                .Where(predicate),
            () => _connections()
                .Where(filter));
    }

    /// <summary>Includes admitted anchors under the self-reachability contract.</summary>
    /// <returns>The description including anchors.</returns>
    public GraphReachableQuery<TGraphKey, TNodeKey> IncludingAnchor() => _include(true);

    /// <summary>Selects the reached node and the direct-connection flag for each result.</summary>
    /// <returns>The connection projection.</returns>
    public GraphQuery<GraphConnection<TGraphKey, TNodeKey>> SelectConnections() => _connections();
}

/// <summary>Queries reachable origin/destination pairs independently of individual search paths.</summary>
/// <typeparam name="TGraphKey">The graph-instance key.</typeparam>
/// <typeparam name="TNodeKey">The complete node key.</typeparam>
[PublicAPI]
public sealed class GraphConnectionQuery<TGraphKey, TNodeKey> : GraphQuery<GraphConnectionPair<TGraphKey, TNodeKey>>
    where TGraphKey : notnull
    where TNodeKey : notnull
{
    private readonly Func<bool, GraphConnectionQuery<TGraphKey, TNodeKey>> _include;

    internal GraphConnectionQuery(
        GraphQueryPlan<GraphConnectionPair<TGraphKey, TNodeKey>> plan,
        Func<bool, GraphConnectionQuery<TGraphKey, TNodeKey>> include
    ) : base(plan)
    {
        _include = include;
    }

    /// <inheritdoc />
    public override GraphConnectionQuery<TGraphKey, TNodeKey> Where(
        Expression<Func<GraphConnectionPair<TGraphKey, TNodeKey>, bool>> predicate
    )
    {
        ArgumentNullException.ThrowIfNull(predicate);
        var filtered = base.Where(predicate);

        return new GraphConnectionQuery<TGraphKey, TNodeKey>(
            filtered.Plan,
            include => _include(include)
                .Where(predicate));
    }

    /// <summary>Includes admitted source-equals-target pairs explicitly.</summary>
    /// <returns>The connection description including self pairs.</returns>
    public GraphConnectionQuery<TGraphKey, TNodeKey> IncludingSelfPairs() => _include(true);
}
