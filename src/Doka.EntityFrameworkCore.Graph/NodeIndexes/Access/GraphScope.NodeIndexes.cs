namespace Doka.EntityFrameworkCore.Graph;

public sealed partial class GraphScope<TGraphKey, TNodeKey, TEdgeKey>
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    /// <summary>Selects one explicitly mapped optional Cartesian search index.</summary>
    /// <param name="name">The name declared on the graph's participating node sources.</param>
    /// <returns>A typed lifecycle handle borrowing this graph and Host rental.</returns>
    /// <remarks>The configured index population is independent of traversal predicates.</remarks>
    public GraphKdIndexAccess<TGraphKey, TNodeKey> KdIndex(
        string name
    ) => new(IndexBinding(name, GraphNodeIndexKind.Kd, null), IndexMutationBinding());

    /// <summary>Selects one explicitly mapped optional ordered index.</summary>
    /// <typeparam name="TSortKey">The exact declared scalar or composite sort-key type.</typeparam>
    /// <param name="name">The name declared on the graph's participating node sources.</param>
    /// <returns>A typed lifecycle handle borrowing this graph and Host rental.</returns>
    /// <remarks>The configured index population is independent of traversal predicates.</remarks>
    public GraphOrderedIndexAccess<TGraphKey, TNodeKey, TSortKey> OrderedIndex<TSortKey>(
        string name
    ) => new(IndexBinding(name, GraphNodeIndexKind.Ordered, typeof(TSortKey)), IndexMutationBinding());

    private GraphNodeIndexBinding<TGraphKey, TNodeKey> IndexBinding(
        string name,
        GraphNodeIndexKind kind,
        Type? sortKeyType
    )
    {
        if (_nodePredicates.Count != 0
            || _edgePredicates.Count != 0
            || _nodeDataPredicates.Count != 0
            || _edgeDataPredicates.Count != 0
            || _asOfUtc is not null)
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.InvalidRequest,
                "Select a named index on an unrestricted graph scope; its population belongs to its declared mapping.");
        }

        return new GraphNodeIndexBinding<TGraphKey, TNodeKey>(
            new GraphExecutionBinding<TGraphKey>(Binding, _identity.Reference, _options),
            name,
            kind,
            sortKeyType);
    }

    private GraphMutationBinding<TGraphKey> IndexMutationBinding() => new(
        Binding,
        _identity,
        _options,
        explicitStructural: true,
        restricted: false);
}
