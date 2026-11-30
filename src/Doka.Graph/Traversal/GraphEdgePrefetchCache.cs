namespace Doka.Graph;

/// <summary>Loads bounded raw source addresses without examining or validating their eventual edge facts.</summary>
internal interface IGraphEdgePrefetchSource<in TNodeKey>
    where TNodeKey : notnull
{
    /// <summary>Gets whether this request selected actual early-source reading.</summary>
    bool IsPrefetchEnabled { get; }

    /// <summary>Prepares only future frontier sources in their existing operation and native read view.</summary>
    ValueTask PrefetchEdgesAsync(
        IEnumerable<TNodeKey> nodes,
        GraphTraversalDirection direction,
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    );
}

/// <summary>Can retain one raw address page before normal demand charges and projects its edge facts.</summary>
internal interface IGraphPrefetchEdgeCursor<TNodeKey, TEdgeKey> : IGraphEdgeCursor<TNodeKey, TEdgeKey>
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    /// <summary>Gets raw-address backing slots, excluding native provider buffers.</summary>
    int PreparedCapacity { get; }

    /// <summary>Closes its native reader before returning; no transition or feature is examined.</summary>
    ValueTask PrepareAsync(
        CancellationToken cancellationToken
    );
}

// WHY: Release awaits owned asynchronous resources, such as readers, enumerators, sessions or cleanup commands, and
// keeps original and cleanup failures in order; a synchronous Dispose would have to block on that work, so the type
// offers only DisposeAsync.
/// <summary>Owns a bounded set of operation-local future cursors and transfers each at ordinary demand.</summary>
internal sealed class GraphEdgePrefetchCache<TNodeKey, TEdgeKey> : IAsyncDisposable
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    private readonly IEqualityComparer<TNodeKey> _comparer;
    private readonly List<Entry> _entries = [];
    private readonly GraphExecutionScope _execution;
    private bool _disposed;
    private int _mapCapacity;

    internal GraphEdgePrefetchCache(
        GraphExecutionScope execution,
        IEqualityComparer<TNodeKey> comparer
    )
    {
        ArgumentNullException.ThrowIfNull(comparer);
        execution.Retain(1);
        _execution = execution;
        _comparer = comparer;
    }

    /// <summary>Releases unused raw pages even when the found target makes their sources unnecessary.</summary>
    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Exception? failure = null;

        // WHY: The cache has at most 128 source slots. One indexed owner avoids a second cleanup
        // ledger and makes disposal independent of Host equality/hash callbacks.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < _entries.Count; index++)
        {
            var entry = _entries[index];
            _execution.Observations?.ChangeCapacity(
                GraphObservationStorage.StructuralPrefetchRows,
                entry.PreparedCapacity,
                0);

            failure = await GraphReadCleanup
                .CaptureAsync(entry.Cursor, failure)
                .ConfigureAwait(false);

            failure = GraphReadCleanup.Release(_execution, 2, failure);
        }

        _entries.Clear();
        _execution.Observations?.ChangeCapacity(GraphObservationStorage.StructuralPrefetchSources, _mapCapacity, 0);
        _mapCapacity = 0;
        GraphReadCleanup.Throw(GraphReadCleanup.Release(_execution, 1, failure));
    }

    /// <summary>Transfers a future cursor after its caller reserves ordinary cursor administration.</summary>
    internal IGraphPrefetchEdgeCursor<TNodeKey, TEdgeKey>? Take(
        TNodeKey node,
        GraphTraversalDirection direction
    )
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        var index = Find(node, direction);

        if (index >= 0)
        {
            var entry = _entries[index];
            _execution.Observations?.ChangeCapacity(
                GraphObservationStorage.StructuralPrefetchRows,
                entry.PreparedCapacity,
                0);

            _execution.Release(2);
            _entries.RemoveAt(index);

            return entry.Cursor;
        }

        return null;
    }

    /// <summary>Loads at most the configured future-source bound without overlapping any native reader.</summary>
    internal async ValueTask PrepareAsync(
        IEnumerable<TNodeKey> nodes,
        GraphTraversalDirection direction,
        int maximum,
        Func<TNodeKey, CancellationToken, ValueTask<IGraphPrefetchEdgeCursor<TNodeKey, TEdgeKey>>> create,
        CancellationToken cancellationToken
    )
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _execution.Checkpoint(cancellationToken);

        foreach (var node in nodes)
        {
            if (_entries.Count >= maximum
                || _execution.RemainingTransitions is 0
                || _execution.RemainingRetainedRecords is < 8)
            {
                break;
            }

            if (Find(node, direction) >= 0)
            {
                continue;
            }

            // WHY: The map entry and unopened future cursor are distinct retained records.
            // Native candidate pages reserve their own bounded rows; aliases are not charged again.
            _execution.Retain(2);
            IGraphPrefetchEdgeCursor<TNodeKey, TEdgeKey>? cursor = null;
            var ownedIndex = -1;

            try
            {
                cursor = await create(node, cancellationToken)
                    .ConfigureAwait(false);

                // WHY: The local now owns the returned cursor inside this cleanup guard. A
                // cancellation after acquisition must close it before any normal preparation.
                _execution.Checkpoint(cancellationToken);
                _entries.Add(new Entry(node, direction, cursor, 0));
                ownedIndex = _entries.Count - 1;

                if (_execution.Observations is { } observations)
                {
                    var capacity = _entries.Capacity;
                    observations.ChangeCapacity(
                        GraphObservationStorage.StructuralPrefetchSources,
                        _mapCapacity,
                        capacity);

                    _mapCapacity = capacity;
                }

                await cursor
                    .PrepareAsync(cancellationToken)
                    .ConfigureAwait(false);

                var preparedCapacity = cursor.PreparedCapacity;
                _entries[ownedIndex] = _entries[ownedIndex] with { PreparedCapacity = preparedCapacity };
                _execution.Observations?.ChangeCapacity(
                    GraphObservationStorage.StructuralPrefetchRows,
                    0,
                    preparedCapacity);
            }
            catch (Exception primary)
            {
                if (ownedIndex >= 0)
                {
                    // WHY: A native comparer can itself fail or change behavior during IO.
                    // Rollback uses the already owned slot and never calls that comparer again.
                    _entries.RemoveAt(ownedIndex);
                }

                var failure = await GraphReadCleanup
                    .CaptureAsync(cursor, primary)
                    .ConfigureAwait(false);

                GraphReadCleanup.Throw(GraphReadCleanup.Release(_execution, 2, failure));

                throw;
            }
        }
    }

    private int Find(
        TNodeKey node,
        GraphTraversalDirection direction
    )
    {
        // WHY: The optional source bound is at most 128, normally two in the comparison.
        // Lookup is the only comparer boundary; all ownership transitions use known integer slots.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < _entries.Count; index++)
        {
            var entry = _entries[index];

            if (entry.Direction == direction
                && _comparer.Equals(entry.Node, node))
            {
                return index;
            }
        }

        return -1;
    }

    private readonly record struct Entry(
        TNodeKey Node,
        GraphTraversalDirection Direction,
        IGraphPrefetchEdgeCursor<TNodeKey, TEdgeKey> Cursor,
        int PreparedCapacity
    );
}
