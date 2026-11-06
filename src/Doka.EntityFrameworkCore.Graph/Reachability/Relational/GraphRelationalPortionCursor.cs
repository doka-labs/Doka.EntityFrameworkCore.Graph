namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Reuses the qualified on-demand edge reader over one bounded native Current portion.</summary>
internal sealed class GraphRelationalPortionCursor<TGraphKey, TNodeKey, TEdgeKey> : IGraphEdgeCursor<TNodeKey, TEdgeKey>
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    private readonly GraphTraversalDirection _direction;
    private readonly GraphExecutionScope _execution;
    private readonly GraphWorksetPortion<TNodeKey> _portion;
    private readonly GraphRelationalReadSource<TGraphKey, TNodeKey, TEdgeKey> _source;

    private IGraphEdgeCursor<TNodeKey, TEdgeKey>? _current;
    private bool _disposed;
    private int _index;

    public GraphRelationalPortionCursor(
        GraphRelationalReadSource<TGraphKey, TNodeKey, TEdgeKey> source,
        GraphWorksetPortion<TNodeKey> portion,
        GraphTraversalDirection direction,
        GraphExecutionScope execution
    )
    {
        _source = source;
        _portion = portion;
        _direction = direction;
        _execution = execution;
    }

    /// <inheritdoc />
    public async ValueTask<GraphEdgeBatch<TNodeKey, TEdgeKey>?> ReadAsync(
        CancellationToken cancellationToken
    )
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _execution.Checkpoint(cancellationToken);

        while (_index < _portion.Nodes.Count)
        {
            var anchor = _portion.Nodes[_index];
            _current ??= await _source
                .OpenEdgesAsync(anchor, _direction, _execution, cancellationToken)
                .ConfigureAwait(false);

            var batch = await _current
                .ReadAsync(cancellationToken)
                .ConfigureAwait(false);

            if (batch is not null)
            {
                try
                {
                    for (var index = 0; index < batch.Count; index++)
                    {
                        // WHY: Core traversal ordinarily applies these rules. The database-frontier
                        // coordinator consumes charged arcs directly, so retain that same authority here.
                        GraphArcRules.Admit(
                            _source.Rules,
                            _source.NodeComparer,
                            anchor,
                            _direction,
                            in batch[index],
                            _execution);
                    }

                    return batch;
                }
                catch (Exception primary)
                {
                    GraphReadCleanup.Throw(GraphReadCleanup.Capture(batch, primary));

                    throw;
                }
            }

            var completed = _current;
            _current = null;
            await completed
                .DisposeAsync()
                .ConfigureAwait(false);

            _index++;
        }

        return null;
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        var current = _current;
        _current = null;
        GraphReadCleanup.Throw(
            await GraphReadCleanup
                .CaptureAsync(current, null)
                .ConfigureAwait(false));
    }
}
