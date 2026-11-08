namespace Doka.Graph;

/// <summary>Supplies exact relevance answers under the same source view and operation budget.</summary>
internal interface IGraphCostRelevance<in TNodeKey>
    where TNodeKey : notnull
{
    /// <summary>Proves whether a node can reach the target; an unfinished search never means false.</summary>
    ValueTask<bool> ContainsAsync(
        TNodeKey node,
        CancellationToken cancellationToken
    );
}

/// <summary>Proves target relevance only for encountered nodes, without a compulsory whole-graph prepass.</summary>
internal sealed class GraphIntegratedCostRelevance<TGraphKey, TNodeKey, TEdgeKey>
    : IGraphCostRelevance<TNodeKey>, IDisposable
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    private readonly GraphTraversalDirection _direction;
    private readonly GraphExecutionScope _execution;
    private readonly Dictionary<TNodeKey, bool> _known;
    private readonly IGraphReadSource<TGraphKey, TNodeKey, TEdgeKey> _source;
    private readonly TNodeKey _target;
    private bool _disposed;

    /// <summary>Binds the same view and native equality domain as the weighted expansion.</summary>
    internal GraphIntegratedCostRelevance(
        IGraphReadSource<TGraphKey, TNodeKey, TEdgeKey> source,
        TNodeKey target,
        GraphTraversalDirection direction,
        GraphExecutionScope execution
    )
    {
        _source = source;
        _target = target;
        _direction = direction;
        _execution = execution;
        _known = new Dictionary<TNodeKey, bool>(source.NodeComparer);
    }

    /// <summary>Gets whether a relevance cursor or record cleanup failed independently of exception type.</summary>
    internal bool CleanupFailed { get; private set; }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        var records = _known.Count;
        _known.Clear();
        var failure = GraphReadCleanup.Release(_execution, records, null);
        CleanupFailed |= failure is not null;
        GraphReadCleanup.Throw(failure);
    }

    /// <inheritdoc />
    public async ValueTask<bool> ContainsAsync(
        TNodeKey node,
        CancellationToken cancellationToken
    )
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _execution.Checkpoint(cancellationToken);

        if (_known.TryGetValue(node, out var known))
        {
            return known;
        }

        // WHY: Reachability ignores cost values, so an irrelevant branch cannot introduce a spurious
        // missing-cost error or a source-reachable but target-irrelevant negative-cycle result.
        var search = new BreadthFirstSearch<TGraphKey, TNodeKey, TEdgeKey>(
            _source,
            _execution,
            node,
            _direction,
            false,
            false,
            false,
            true,
            cancellationToken);

        var found = false;
        Exception? failure = null;

        try
        {
            while (await search
                .MoveNextAsync()
                .ConfigureAwait(false))
            {
                if (_source.NodeComparer.Equals(search.Current.NodeKey, _target))
                {
                    found = true;

                    break;
                }
            }

            _execution.Checkpoint(cancellationToken);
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
        _execution.Retain(1);

        try
        {
            _known.Add(node, found);
        }
        catch (Exception primary)
        {
            GraphReadCleanup.Throw(GraphReadCleanup.Release(_execution, 1, primary));

            throw;
        }

        return found;
    }
}
