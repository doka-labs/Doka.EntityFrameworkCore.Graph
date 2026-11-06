namespace Doka.Graph;

/// <summary>Owns a completed unweighted target-ancestor relation without joining away absent costs.</summary>
internal sealed class GraphTargetRelevance<TGraphKey, TNodeKey, TEdgeKey> : IGraphCostRelevance<TNodeKey>, IDisposable
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    private readonly GraphExecutionScope _execution;
    private readonly HashSet<TNodeKey> _nodes;
    private bool _complete;
    private bool _disposed;

    /// <summary>Creates an empty owner under the same operation's budget and identity domain.</summary>
    internal GraphTargetRelevance(
        GraphExecutionScope execution,
        IEqualityComparer<TNodeKey> comparer
    )
    {
        _execution = execution;
        _nodes = new HashSet<TNodeKey>(comparer);
    }

    /// <summary>Gets whether cleanup failed independently of the exception's type.</summary>
    internal bool CleanupFailed { get; private set; }

    /// <summary>Gets the cardinality only after the entire reverse relation has completed.</summary>
    internal int Count => _complete
        ? _nodes.Count
        : throw new InvalidOperationException("Target relevance is not complete.");

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        var count = _nodes.Count;
        _nodes.Clear();
        var failure = GraphReadCleanup.Release(_execution, count, null);
        CleanupFailed |= failure is not null;
        GraphReadCleanup.Throw(failure);
    }

    /// <inheritdoc />
    public ValueTask<bool> ContainsAsync(
        TNodeKey node,
        CancellationToken cancellationToken
    )
    {
        _execution.Checkpoint(cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();

        return ValueTask.FromResult(Contains(node));
    }

    /// <summary>Tests a completed relation; a prefix cannot prove the absence of a source-to-target route.</summary>
    internal bool Contains(
        TNodeKey node
    ) => _complete
        ? _nodes.Contains(node)
        : throw new InvalidOperationException("Target relevance is not complete.");

    /// <summary>
    /// Completes reverse reachability under the original source, admission, view and execution scope.
    /// </summary>
    internal async ValueTask BuildAsync(
        IGraphReadSource<TGraphKey, TNodeKey, TEdgeKey> source,
        TNodeKey target,
        GraphTraversalDirection direction,
        CancellationToken cancellationToken
    )
    {
        var reverse = direction is GraphTraversalDirection.Forward
            ? GraphTraversalDirection.Reverse
            : GraphTraversalDirection.Forward;

        var search = new BreadthFirstSearch<TGraphKey, TNodeKey, TEdgeKey>(
            source,
            _execution,
            target,
            reverse,
            false,
            false,
            false,
            true,
            cancellationToken);

        Exception? failure = null;

        try
        {
            while (await search
                .MoveNextAsync()
                .ConfigureAwait(false))
            {
                var node = search.Current.NodeKey;
                _execution.Retain(1);
                var added = false;

                try
                {
                    added = _nodes.Add(node);
                }
                catch (Exception primary)
                {
                    GraphReadCleanup.Throw(GraphReadCleanup.Release(_execution, 1, primary));

                    throw;
                }

                if (!added)
                {
                    _execution.Release(1);
                }
            }

            _execution.Checkpoint(cancellationToken);
            _complete = true;
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = await GraphReadCleanup
            .CaptureAsync(search, failure)
            .ConfigureAwait(false);

        CleanupFailed |= search.CleanupFailed;
        GraphReadCleanup.Throw(failure);
    }
}
