namespace Doka.EntityFrameworkCore.Graph;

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
        var node = Expression.Property(parameter, nameof(GraphConnection<,>.Node));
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
