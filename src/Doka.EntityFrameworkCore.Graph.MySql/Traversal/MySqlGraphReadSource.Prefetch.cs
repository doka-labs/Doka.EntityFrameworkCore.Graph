namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphReadSource<TGraphKey, TNodeKey, TEdgeKey>
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    private GraphEdgePrefetchCache<TNodeKey, TEdgeKey>? _prefetch;

    /// <inheritdoc />
    public bool IsPrefetchEnabled => _request.Binding.Options.Algorithms?.PrefetchSourceCount is > 0;

    /// <inheritdoc />
    public async ValueTask PrefetchEdgesAsync(
        IEnumerable<TNodeKey> nodes,
        GraphTraversalDirection direction,
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    )
    {
        var maximum = _request.Binding.Options.Algorithms?.PrefetchSourceCount ?? 0;

        if (maximum == 0)
        {
            return;
        }

        var session = await SessionAsync(execution, cancellationToken)
            .ConfigureAwait(false);

        var cache = _prefetch ??= new GraphEdgePrefetchCache<TNodeKey, TEdgeKey>(execution, NodeComparer);

        // WHY: Matches the cursor factory contract of GraphEdgePrefetchCache.PrepareAsync and completes synchronously.
        ValueTask<IGraphPrefetchEdgeCursor<TNodeKey, TEdgeKey>> Create(
            TNodeKey node,
            CancellationToken operationCancellationToken
        )
        {
            execution.Checkpoint(operationCancellationToken);

            return ValueTask.FromResult<IGraphPrefetchEdgeCursor<TNodeKey, TEdgeKey>>(
                new MySqlGraphEdgeCursor<TGraphKey, TNodeKey, TEdgeKey>(_request, this, session, node, direction));
        }

        await cache
            .PrepareAsync(nodes, direction, maximum, Create, cancellationToken)
            .ConfigureAwait(false);
    }
}
