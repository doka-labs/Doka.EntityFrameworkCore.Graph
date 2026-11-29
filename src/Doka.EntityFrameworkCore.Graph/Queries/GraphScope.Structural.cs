namespace Doka.EntityFrameworkCore.Graph;

public sealed partial class GraphScope<TGraphKey, TNodeKey, TEdgeKey>
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    /// <summary>Selects stored structure without evaluating temporal availability or duration roles.</summary>
    /// <returns>A new structural description borrowing the same context rental.</returns>
    public GraphScope<TGraphKey, TNodeKey, TEdgeKey> Structural()
    {
        Binding.Validate();

        return new GraphScope<TGraphKey, TNodeKey, TEdgeKey>(this, explicitStructural: true, replaceView: true);
    }

    /// <summary>Selects availability at one explicit instant while preserving every query tick.</summary>
    /// <param name="instant">The input instant interpreted once by the mapping's time policy.</param>
    /// <returns>A new immutable temporal description borrowing the same context rental.</returns>
    public GraphScope<TGraphKey, TNodeKey, TEdgeKey> AsOf(
        DateTime instant
    )
    {
        Binding.Validate();
        var utc = (Binding.Descriptor.TimePolicy ?? GraphTimePolicy.Ticks).ToUtc(instant);

        return new GraphScope<TGraphKey, TNodeKey, TEdgeKey>(
            this,
            explicitStructural: false,
            asOfUtc: utc,
            replaceView: true);
    }

    /// <summary>Selects availability at an offset-bearing instant without reducing query precision.</summary>
    /// <param name="instant">The definite input moment.</param>
    /// <returns>A new immutable temporal description borrowing the same context rental.</returns>
    public GraphScope<TGraphKey, TNodeKey, TEdgeKey> AsOf(
        DateTimeOffset instant
    ) => AsOf(instant.UtcDateTime);

    /// <summary>Selects call budgets while retaining independently effective host defaults and hard limits.</summary>
    /// <param name="options">Call dimensions; omitted dimensions use host defaults under host ceilings.</param>
    /// <returns>A new immutable scope; no execution clock or data IO starts.</returns>
    public GraphScope<TGraphKey, TNodeKey, TEdgeKey> WithQueryOptions(
        GraphQueryOptions options
    )
    {
        ArgumentNullException.ThrowIfNull(options);
        Binding.Validate();
        _ = GraphQueryOptions.Resolve(options, Binding.QueryDefaults, Binding.QueryLimits);

        return new GraphScope<TGraphKey, TNodeKey, TEdgeKey>(this, options: options);
    }

    /// <summary>Restricts traversal admission, including intermediate nodes, independently of population.</summary>
    /// <param name="predicate">The typed reference predicate consumed by native admission queries.</param>
    /// <returns>A new scope accumulating this traversal condition.</returns>
    /// <remarks>
    /// Predicate dependencies must remain stable until execution completes; separate executions use current values.
    /// Graph retains the expression without snapshotting captured state.
    /// </remarks>
    public GraphScope<TGraphKey, TNodeKey, TEdgeKey> WhereTraversalNodes(
        Expression<Func<NodeReference<TGraphKey, TNodeKey>, bool>> predicate
    )
    {
        ArgumentNullException.ThrowIfNull(predicate);
        Binding.Validate();

        return new GraphScope<TGraphKey, TNodeKey, TEdgeKey>(
            this,
            nodePredicates: Append(_nodePredicates, predicate));
    }

    /// <summary>Restricts traversable original edges independently of result filtering.</summary>
    /// <param name="predicate">The typed edge-reference predicate consumed before traversal admission.</param>
    /// <returns>A new scope accumulating this traversal condition.</returns>
    /// <inheritdoc cref="WhereTraversalNodes" path="/remarks" />
    public GraphScope<TGraphKey, TNodeKey, TEdgeKey> WhereTraversalEdges(
        Expression<Func<EdgeReference<TGraphKey, TNodeKey, TEdgeKey>, bool>> predicate
    )
    {
        ArgumentNullException.ThrowIfNull(predicate);
        Binding.Validate();

        return new GraphScope<TGraphKey, TNodeKey, TEdgeKey>(
            this,
            edgePredicates: Append(_edgePredicates, predicate));
    }

    /// <summary>Restricts traversal through an explicitly mapped node-data projection or node source.</summary>
    /// <typeparam name="TEntity">The explicitly mapped host-data type, distinct from graph membership.</typeparam>
    /// <param name="predicate">The host expression retained for ordinary EF translation.</param>
    /// <returns>A new scope accumulating this data admission condition.</returns>
    /// <inheritdoc cref="WhereTraversalNodes" path="/remarks" />
    public GraphScope<TGraphKey, TNodeKey, TEdgeKey> WhereTraversalNodeData<TEntity>(
        Expression<Func<TEntity, bool>> predicate
    )
        where TEntity : class
    {
        ArgumentNullException.ThrowIfNull(predicate);
        Binding.Validate();
        var condition = new GraphTraversalDataPredicate(typeof(TEntity), predicate);

        return new GraphScope<TGraphKey, TNodeKey, TEdgeKey>(
            this,
            nodeDataPredicates: Append(_nodeDataPredicates, condition));
    }

    /// <summary>Restricts traversal through an explicitly mapped edge-data source.</summary>
    /// <typeparam name="TEntity">The mapped edge host-data type.</typeparam>
    /// <param name="predicate">The host expression retained for ordinary EF translation.</param>
    /// <returns>A new scope accumulating this data admission condition.</returns>
    /// <inheritdoc cref="WhereTraversalNodes" path="/remarks" />
    public GraphScope<TGraphKey, TNodeKey, TEdgeKey> WhereTraversalEdgeData<TEntity>(
        Expression<Func<TEntity, bool>> predicate
    )
        where TEntity : class
    {
        ArgumentNullException.ThrowIfNull(predicate);
        Binding.Validate();
        var condition = new GraphTraversalDataPredicate(typeof(TEntity), predicate);

        return new GraphScope<TGraphKey, TNodeKey, TEdgeKey>(
            this,
            edgeDataPredicates: Append(_edgeDataPredicates, condition));
    }

    /// <summary>Tests population existence independently of traversal admission.</summary>
    /// <param name="key">The complete node key within this graph instance.</param>
    /// <param name="cancellationToken">The host operation cancellation signal.</param>
    /// <returns>False for an absent population member; an absent required graph remains a reference failure.</returns>
    public Task<bool> ContainsNodeAsync(
        TNodeKey key,
        CancellationToken cancellationToken
    )
    {
        var request = CreateRequest(GraphStructuralOperation.ContainsNode, key, default!, false);

        return request
            .Binding
            .ResolveExecutor()
            .ContainsNodeAsync(request, cancellationToken);
    }

    /// <summary>Describes exact or exploratory reachability for two required population members.</summary>
    /// <param name="source">The complete required source-node key.</param>
    /// <param name="target">The complete required target-node key.</param>
    /// <returns>An immutable query description; construction performs no data IO.</returns>
    public GraphReachabilityQuery ReachabilityBetween(
        TNodeKey source,
        TNodeKey target
    )
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(target);
        Binding.Validate();

        return new GraphReachabilityQuery(
            new GraphReachabilityQuery.TypedOperation<TGraphKey, TNodeKey, TEdgeKey>(this, source, target));
    }

    /// <summary>Executes the same exact reachability terminal exposed by ReachabilityBetween.</summary>
    /// <param name="source">The complete required source-node key.</param>
    /// <param name="target">The complete required target-node key.</param>
    /// <param name="cancellationToken">The host operation cancellation signal.</param>
    /// <returns>A proved truth value; incomplete proof is never returned as false.</returns>
    public Task<bool> CanReachAsync(
        TNodeKey source,
        TNodeKey target,
        CancellationToken cancellationToken
    ) => ReachabilityBetween(source, target)
        .ExecuteAsync(cancellationToken);

    /// <summary>Describes admissible or minimum-edge structural paths for two required node keys.</summary>
    /// <param name="source">The complete required source-node key.</param>
    /// <param name="target">The complete required target-node key.</param>
    /// <returns>An immutable path query sharing this scope's view, admission and host limits.</returns>
    public GraphPathQuery<TGraphKey, TNodeKey, TEdgeKey> PathsBetween(
        TNodeKey source,
        TNodeKey target
    )
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(target);
        Binding.Validate();

        return new GraphPathQuery<TGraphKey, TNodeKey, TEdgeKey>(this, source, target);
    }

    /// <summary>Captures a complete terminal without resolving its executor or starting execution.</summary>
    internal GraphStructuralRequest<TGraphKey, TNodeKey, TEdgeKey> CreateRequest(
        GraphStructuralOperation operation,
        TNodeKey source,
        TNodeKey target,
        bool exploratory,
        GraphTraversalDirection direction = GraphTraversalDirection.Forward
    )
    {
        Binding.Validate();
        var binding = new GraphExecutionBinding<TGraphKey>(Binding, _identity.Reference, _options);
        var contains = operation is GraphStructuralOperation.ContainsNode;

        // WHY: Population existence is independent of traversal admission, including an always-false predicate.
        return new GraphStructuralRequest<TGraphKey, TNodeKey, TEdgeKey>(
            binding,
            operation,
            source,
            target,
            exploratory,
            _explicitStructural,
            contains
                ? []
                : _nodePredicates,
            contains
                ? []
                : _edgePredicates,
            contains
                ? []
                : _nodeDataPredicates,
            contains
                ? []
                : _edgeDataPredicates,
            direction,
            _asOfUtc);
    }

    private static ReadOnlyCollection<T> Append<T>(
        IReadOnlyList<T> previous,
        T value
    )
    {
        var copy = new T[previous.Count + 1];

        // WHY: The indexed source is copied once into a new private description without exposing mutable storage.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < previous.Count; index++)
        {
            copy[index] = previous[index];
        }

        copy[previous.Count] = value;

        return Array.AsReadOnly(copy);
    }
}
