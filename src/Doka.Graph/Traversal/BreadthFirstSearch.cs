namespace Doka.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
// WHY: Release awaits owned asynchronous resources, such as readers, enumerators, sessions or cleanup commands, and
// keeps original and cleanup failures in order; a synchronous Dispose would have to block on that work, so the type
// offers only DisposeAsync.
/// <summary>Shares admission, bounded expansion and canonical discovery across structural terminals.</summary>
/// <remarks>
/// Current is borrowed until the next move. The explicit enumerator permits cleanup to preserve a
/// primary read failure together with disposal failures, including when a consumer stops early.
/// </remarks>
internal sealed class BreadthFirstSearch<TGraphKey, TNodeKey, TEdgeKey>
    : IAsyncEnumerator<GraphSearchVisit<TNodeKey, TEdgeKey>>
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    private readonly CancellationToken _cancellationToken;
    private readonly bool _directOnly;
    private readonly GraphTraversalDirection _direction;
    private readonly bool _emitEdges;
    private readonly GraphExecutionScope _execution;
    private readonly IGraphReadSource<TGraphKey, TNodeKey, TEdgeKey> _source;
    private readonly TNodeKey _start;
    private readonly bool _trackDiscoveries;
    private GraphFrontier<TNodeKey> _active;
    private GraphEdgeBatch<TNodeKey, TEdgeKey>? _batch;
    private GraphSearchVisit<TNodeKey, TEdgeKey> _current;
    private IGraphEdgeCursor<TNodeKey, TEdgeKey>? _cursor;
    private bool _cursorReserved;
    private bool _disposed;
    private bool _hasCurrent;
    private int _row;
    private bool _seeded;

    /// <summary>Creates fixed execution state without reading edges or allocating graph records.</summary>
    internal BreadthFirstSearch(
        IGraphReadSource<TGraphKey, TNodeKey, TEdgeKey> source,
        GraphExecutionScope execution,
        TNodeKey start,
        GraphTraversalDirection direction,
        bool retainWitnesses,
        bool directOnly,
        bool emitEdges,
        bool trackDiscoveries,
        CancellationToken cancellationToken
    )
    {
        _source = source;
        _execution = execution;
        _start = start;
        _direction = direction;
        _directOnly = directOnly;
        _emitEdges = emitEdges;
        _trackDiscoveries = trackDiscoveries;
        _cancellationToken = cancellationToken;
        State = new GraphSearchState<TNodeKey, TEdgeKey>(
            execution,
            source.NodeComparer,
            retainWitnesses,
            trackDiscoveries);
    }

    /// <summary>Gets the concrete search owner used only for requested stable path reconstruction.</summary>
    internal GraphSearchState<TNodeKey, TEdgeKey> State { get; }

    /// <summary>Gets whether any cleanup owner failed, independently of the failure's exception type.</summary>
    internal bool CleanupFailed { get; private set; }

    /// <inheritdoc />
    public GraphSearchVisit<TNodeKey, TEdgeKey> Current => _hasCurrent
        ? _current
        : throw new InvalidOperationException("The search has no current borrowed event.");

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <inheritdoc />
    public async ValueTask<bool> MoveNextAsync()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _hasCurrent = false;

        try
        {
            _execution.Checkpoint(_cancellationToken);

            if (!_seeded)
            {
                _seeded = true;
                _current = new GraphSearchVisit<TNodeKey, TEdgeKey>(_start, State.Seed(_start));
                _hasCurrent = true;

                return true;
            }

            while (true)
            {
                _execution.Checkpoint(_cancellationToken);

                if (_batch is { } batch
                    && _row < batch.Count)
                {
                    var row = _row++;

                    if (TryExamine(batch, row, out var visit))
                    {
                        _current = visit;
                        _hasCurrent = true;

                        return true;
                    }

                    continue;
                }

                _batch?.Dispose();
                _batch = null;

                if (_cursor is { } cursor)
                {
                    _execution.Checkpoint(_cancellationToken);
                    _batch = await cursor
                        .ReadAsync(_cancellationToken)
                        .ConfigureAwait(false);

                    _execution.Checkpoint(_cancellationToken);
                    _row = 0;

                    if (_batch is not null)
                    {
                        if (_batch.Count == 0)
                        {
                            throw new InvalidOperationException("A source must report EOF without an empty batch.");
                        }

                        continue;
                    }

                    await CloseCursorAsync()
                        .ConfigureAwait(false);

                    State.EndExpansion();
                }

                if (!State.BeginExpansion(out _active))
                {
                    _execution.Checkpoint(_cancellationToken);
                    await DisposeAsync()
                        .ConfigureAwait(false);

                    return false;
                }

                if (_source is IGraphEdgePrefetchSource<TNodeKey> { IsPrefetchEnabled: true } prefetch)
                {
                    await prefetch
                        .PrefetchEdgesAsync(
                            State.PendingNodes(),
                            _direction,
                            _execution,
                            _cancellationToken)
                        .ConfigureAwait(false);
                }

                _execution.Retain(1);
                _cursorReserved = true;
                _cursor = await _source
                        .OpenEdgesAsync(
                            _active.NodeKey,
                            _direction,
                            _execution,
                            _cancellationToken)
                        .ConfigureAwait(false)
                    ?? throw new InvalidOperationException("The source returned a null edge cursor.");
            }
        }
        catch (Exception primary)
        {
            var failure = await DisposeCoreAsync(primary)
                .ConfigureAwait(false);

            GraphReadCleanup.Throw(failure);

            throw;
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        var failure = await DisposeCoreAsync(null)
            .ConfigureAwait(false);

        GraphReadCleanup.Throw(failure);
    }

    /// <summary>Examines rejected and duplicate transitions too, then applies one canonical discovery rule.</summary>
    private bool TryExamine(
        GraphEdgeBatch<TNodeKey, TEdgeKey> batch,
        int row,
        out GraphSearchVisit<TNodeKey, TEdgeKey> visit
    )
    {
        ref readonly var arc = ref batch[row];

        if (!GraphArcRules.Admit(
            _source.Rules,
            _source.NodeComparer,
            _active.NodeKey,
            _direction,
            in arc,
            _execution))
        {
            visit = default;

            return false;
        }

        var witnessIndex = -1;
        var discovered = _trackDiscoveries
            && State.Discover(in arc, _active.WitnessIndex, !_directOnly, out witnessIndex);

        if (!discovered
            && !_emitEdges)
        {
            visit = default;

            return false;
        }

        visit = new GraphSearchVisit<TNodeKey, TEdgeKey>(_active.NodeKey, batch, row, discovered, witnessIndex);

        return true;
    }

    /// <summary>Closes the source cursor before relinquishing its separately reserved administration record.</summary>
    private async Task CloseCursorAsync()
    {
        var cursor = _cursor;
        _cursor = null;
        var failure = await GraphReadCleanup
            .CaptureAsync(cursor, null)
            .ConfigureAwait(false);

        CleanupFailed |= failure is not null;

        if (_cursorReserved)
        {
            _cursorReserved = false;

            try
            {
                _execution.Release(1);
            }
            catch (Exception cleanup)
            {
                CleanupFailed = true;
                failure = GraphReadCleanup.Combine(failure, cleanup);
            }
        }

        GraphReadCleanup.Throw(failure);
    }

    /// <summary>Attempts every concrete owner even if another cleanup fails.</summary>
    private async ValueTask<Exception?> DisposeCoreAsync(
        Exception? primary
    )
    {
        if (_disposed)
        {
            return primary;
        }

        _disposed = true;
        _hasCurrent = false;
        _current = default;
        var batch = _batch;
        _batch = null;
        var failure = GraphReadCleanup.Capture(batch, primary);
        CleanupFailed |= !ReferenceEquals(failure, primary);

        try
        {
            await CloseCursorAsync()
                .ConfigureAwait(false);
        }
        catch (Exception cleanup)
        {
            CleanupFailed = true;
            failure = GraphReadCleanup.Combine(failure, cleanup);
        }

        var beforeStateCleanup = failure;
        failure = GraphReadCleanup.Capture(State, failure);
        CleanupFailed |= !ReferenceEquals(failure, beforeStateCleanup);

        return failure;
    }
}
