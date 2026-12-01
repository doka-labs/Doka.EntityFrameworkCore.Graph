namespace Doka.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
// WHY: Release awaits owned asynchronous resources, such as readers, enumerators, sessions or cleanup commands, and
// keeps original and cleanup failures in order; a synchronous Dispose would have to block on that work, so the type
// offers only DisposeAsync.
/// <summary>Adapts the ordered finite exception contract without materializing the complete stream.</summary>
/// <remarks>Unlike arbitrary true-bound cuts, finite batches promise disjoint order and bounded coverage.</remarks>
internal sealed class GraphFiniteRecurrenceCuts : IAsyncDisposable
{
    private readonly GraphTickRange _demand;
    private readonly GraphExecutionScope _execution;
    private readonly IGraphRecurrenceExceptionSource _source;
    private GraphWindowBatch? _batch;

    private IGraphRecurrenceExceptionCursor? _cursor;
    private bool _disposed;
    private bool _ended;
    private bool _innerReserved;
    private long? _lastEnd;
    private bool _opened;
    private int _row;

    public GraphFiniteRecurrenceCuts(
        IGraphRecurrenceExceptionSource source,
        GraphTickRange demand,
        GraphExecutionScope execution
    )
    {
        _source = source;
        _demand = demand;
        _execution = execution;
        _row = -1;
    }

    /// <summary>Borrows the current validated row until the next move or adapter disposal.</summary>
    internal GraphTickRange Current
    {
        get
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            return _batch![_row];
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        var failure = GraphReadCleanup.Capture(_batch, null);
        _batch = null;
        var cursor = _cursor;
        _cursor = null;

        if (cursor is not null)
        {
            _execution.Observations?.RecordWork(GraphObservationMetric.CursorCleanups);
        }

        failure = await GraphReadCleanup
            .CaptureAsync(cursor, failure)
            .ConfigureAwait(false);

        if (_innerReserved)
        {
            _innerReserved = false;
            failure = GraphReadCleanup.Release(_execution, 1, failure, GraphRetainedRole.SourceCursor);
        }

        GraphReadCleanup.Throw(failure);
    }

    /// <summary>Validates each complete borrowed batch before exposing any of its exception rows.</summary>
    internal async ValueTask<bool> MoveNextAsync(
        CancellationToken cancellationToken
    )
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        using var linked = GraphRecurrenceCancellation.Link(_execution, ref cancellationToken);
        _execution.Checkpoint(cancellationToken);

        while (!_ended)
        {
            _execution.Checkpoint(cancellationToken);

            if (_batch is { } batch
                && ++_row < batch.Count)
            {
                return true;
            }

            var old = _batch;
            _batch = null;
            old?.Dispose();

            if (!_opened)
            {
                _opened = true;
                _execution.Retain(1, GraphRetainedRole.SourceCursor);
                _innerReserved = true;
                _execution.Observations?.RecordWork(GraphObservationMetric.AvailabilitySourceOpens);
                _cursor = await _source
                        .OpenAsync(_demand, _execution, cancellationToken)
                        .ConfigureAwait(false)
                    ?? throw new InvalidOperationException("The exception source returned a null cursor.");
            }

            _execution.Observations?.RecordWork(GraphObservationMetric.AvailabilitySourceReads);
            _batch = await _cursor!
                .ReadAsync(cancellationToken)
                .ConfigureAwait(false);

            _row = -1;

            if (_batch is null)
            {
                _execution.Observations?.RecordWork(GraphObservationMetric.AvailabilitySourceEofs);
                _ended = true;

                break;
            }

            _execution.Observations?.RecordWork(GraphObservationMetric.AvailabilityRowsReturned, _batch.Count);

            if (_batch.Count == 0)
            {
                throw new InvalidOperationException("An exception source must report EOF without an empty batch.");
            }

            for (var index = 0; index < _batch.Count; index++)
            {
                _execution.Checkpoint(cancellationToken);
                var cut = _batch[index];

                if (cut.IsEmpty
                    || cut.StartInclusive < _demand.StartInclusive
                    || cut.EndExclusive > _demand.EndExclusive
                    || (_lastEnd is { } previous && cut.StartInclusive < previous))
                {
                    throw new InvalidOperationException("Exception batches must be sorted disjoint coverage ranges.");
                }

                _lastEnd = cut.EndExclusive;
            }
        }

        return false;
    }
}
