namespace Doka.EntityFrameworkCore.Graph;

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
