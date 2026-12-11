namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Queries reachable origin/destination pairs independently of individual search paths.</summary>
/// <typeparam name="TGraphKey">The graph-instance key.</typeparam>
/// <typeparam name="TNodeKey">The complete node key.</typeparam>
[PublicAPI]
public sealed class GraphConnectionQuery<TGraphKey, TNodeKey> : GraphQuery<GraphConnectionPair<TGraphKey, TNodeKey>>
    where TGraphKey : notnull
    where TNodeKey : notnull
{
    private readonly Func<GraphSelfPairs, GraphConnectionQuery<TGraphKey, TNodeKey>> _include;
    private readonly GraphSelfPairs _selfPairs;

    internal GraphConnectionQuery(
        GraphQueryPlan<GraphConnectionPair<TGraphKey, TNodeKey>> plan,
        GraphSelfPairs selfPairs,
        Func<GraphSelfPairs, GraphConnectionQuery<TGraphKey, TNodeKey>> include
    ) : base(plan)
    {
        _selfPairs = selfPairs;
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
            _selfPairs,
            include => _include(include)
                .Where(predicate));
    }

    /// <summary>Includes admitted source-equals-target pairs explicitly.</summary>
    /// <returns>The connection description including self pairs.</returns>
    /// <exception cref="InvalidOperationException">
    /// The query already includes only cyclic self pairs through <see cref="IncludingCyclicSelfPairs" />.
    /// </exception>
    public GraphConnectionQuery<TGraphKey, TNodeKey> IncludingSelfPairs() => Include(GraphSelfPairs.All);

    /// <summary>Includes a source-equals-target pair only when a path of at least one edge returns to the node.</summary>
    /// <returns>The connection description including cyclic self pairs.</returns>
    /// <remarks>
    /// A node reaches itself through a self edge or a cycle. Such a pair is direct exactly when the node has an
    /// admitted self edge. A selected node without such a path yields no self pair. All other pairs are unchanged.
    /// </remarks>
    /// <exception cref="InvalidOperationException">
    /// The query already includes every self pair through <see cref="IncludingSelfPairs" />.
    /// </exception>
    public GraphConnectionQuery<TGraphKey, TNodeKey> IncludingCyclicSelfPairs() => Include(GraphSelfPairs.Cyclic);

    private GraphConnectionQuery<TGraphKey, TNodeKey> Include(
        GraphSelfPairs selfPairs
    )
    {
        if (_selfPairs is not GraphSelfPairs.Excluded
            && _selfPairs != selfPairs)
        {
            throw new InvalidOperationException(
                "A connection query includes either every self pair or only cyclic self pairs, not both.");
        }

        return _include(selfPairs);
    }
}
