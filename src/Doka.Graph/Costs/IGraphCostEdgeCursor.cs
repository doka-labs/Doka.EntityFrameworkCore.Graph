namespace Doka.Graph;

/// <summary>Reads bounded weighted projections without returning an open native reader.</summary>
internal interface IGraphCostEdgeCursor<TNodeKey, TEdgeKey, TCost> : IAsyncDisposable
    where TNodeKey : notnull
    where TEdgeKey : notnull
    where TCost : struct
{
    /// <summary>Returns a nonempty owned batch, or null EOF without allocating an end batch.</summary>
    ValueTask<GraphCostEdgeBatch<TNodeKey, TEdgeKey, TCost>?> ReadAsync(
        CancellationToken cancellationToken
    );
}

// WHY: Release awaits owned asynchronous resources, such as readers, enumerators, sessions or cleanup commands, and
// keeps original and cleanup failures in order; a synchronous Dispose would have to block on that work, so the type
// offers only DisposeAsync.
/// <summary>Owns one concrete weighted cursor and its current batch, preserving cleanup failure provenance.</summary>
internal sealed class GraphCostExpansion<TGraphKey, TNodeKey, TEdgeKey, TCost> : IAsyncDisposable
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
    where TCost : struct
{
    private readonly GraphExecutionScope _execution;
    private GraphCostEdgeBatch<TNodeKey, TEdgeKey, TCost>? _batch;
    private IGraphCostEdgeCursor<TNodeKey, TEdgeKey, TCost>? _cursor;
    private bool _disposed;
    private bool _reserved;

    /// <summary>Creates fixed owner metadata without allocating or reserving projection records.</summary>
    internal GraphCostExpansion(
        GraphExecutionScope execution
    )
    {
        _execution = execution;
    }

    /// <summary>
    /// Gets whether disposal, rather than search work, failed even if its exception is a budget exception.
    /// </summary>
    internal bool CleanupFailed { get; private set; }

    /// <inheritdoc />
    public async ValueTask DisposeAsync() => GraphReadCleanup.Throw(
        await CloseAsync(null)
            .ConfigureAwait(false));

    /// <summary>Reserves cursor administration before the source opens its native resources.</summary>
    internal async ValueTask OpenAsync(
        IGraphCostReadSource<TGraphKey, TNodeKey, TEdgeKey, TCost> source,
        TNodeKey node,
        GraphTraversalDirection direction,
        CancellationToken cancellationToken
    )
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _execution.Retain(1);
        _reserved = true;
        _cursor = await source
                .OpenCostEdgesAsync(node, direction, _execution, cancellationToken)
                .ConfigureAwait(false)
            ?? throw new InvalidOperationException("The source returned a null weighted edge cursor.");
    }

    /// <summary>Releases the previous borrowed batch before reading another bounded closed-reader projection.</summary>
    internal async ValueTask<GraphCostEdgeBatch<TNodeKey, TEdgeKey, TCost>?> ReadAsync(
        CancellationToken cancellationToken
    )
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var old = _batch;
        _batch = null;
        var cleanup = GraphReadCleanup.Capture(old, null);
        CleanupFailed |= cleanup is not null;
        GraphReadCleanup.Throw(cleanup);
        _execution.Checkpoint(cancellationToken);
        _batch = await (_cursor ?? throw new InvalidOperationException("The weighted cursor is not open."))
            .ReadAsync(cancellationToken)
            .ConfigureAwait(false);

        _execution.Checkpoint(cancellationToken);

        return _batch is { Count: 0 }
            ? throw new InvalidOperationException("A source must report EOF without an empty weighted batch.")
            : _batch;
    }

    /// <summary>Attempts all resource owners and retains an existing primary failure.</summary>
    internal async ValueTask<Exception?> CloseAsync(
        Exception? primary
    )
    {
        if (_disposed)
        {
            return primary;
        }

        _disposed = true;

        var batch = _batch;
        _batch = null;

        var failure = GraphReadCleanup.Capture(batch, primary);
        CleanupFailed |= !ReferenceEquals(failure, primary);

        var cursor = _cursor;
        _cursor = null;

        var beforeCursor = failure;
        failure = await GraphReadCleanup
            .CaptureAsync(cursor, failure)
            .ConfigureAwait(false);

        CleanupFailed |= !ReferenceEquals(failure, beforeCursor);

        if (_reserved)
        {
            _reserved = false;
            var beforeRelease = failure;
            failure = GraphReadCleanup.Release(_execution, 1, failure);
            CleanupFailed |= !ReferenceEquals(failure, beforeRelease);
        }

        return failure;
    }
}
