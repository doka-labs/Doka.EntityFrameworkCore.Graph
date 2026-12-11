namespace Doka.Graph;

/// <summary>Adapts an actual immutable canonical exception set to bounded operation-owned reads.</summary>
internal sealed class GraphWindowSetExceptionSource : IGraphRecurrenceExceptionSource
{
    private readonly int _batchSize;
    private readonly GraphWindowSet _windows;

    /// <summary>Declares this rule's complete canonical exceptions without copying their historical storage.</summary>
    internal GraphWindowSetExceptionSource(
        GraphWindowSet windows,
        int batchSize = 32
    )
    {
        ArgumentNullException.ThrowIfNull(windows);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(batchSize);
        _windows = windows;
        _batchSize = batchSize;
    }

    /// <inheritdoc />
    public ValueTask<IGraphRecurrenceExceptionCursor> OpenAsync(
        GraphTickRange coverage,
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        execution.Checkpoint(cancellationToken);

        return ValueTask.FromResult<IGraphRecurrenceExceptionCursor>(
            new Cursor(_windows, coverage, execution, _batchSize));
    }

    /// <summary>Retains a canonical-set reference and read position without copying its historical relation.</summary>
    private sealed class Cursor : IGraphRecurrenceExceptionCursor, IDisposable
    {
        private readonly int _batchSize;
        private readonly GraphTickRange _coverage;
        private readonly GraphExecutionScope _execution;
        private readonly GraphWindowSet _windows;
        private bool _disposed;
        private int _index;

        /// <summary>Finds the first possible overlap by excluded endpoints before any output allocation.</summary>
        internal Cursor(
            GraphWindowSet windows,
            GraphTickRange coverage,
            GraphExecutionScope execution,
            int batchSize
        )
        {
            _windows = windows;
            _coverage = coverage;
            _execution = execution;
            _batchSize = batchSize;
            var low = 0;
            var high = windows.Count;

            while (low < high)
            {
                execution.Checkpoint();
                var middle = low + (high - low) / 2;
                var end = windows[middle].End;

                if (end is { } finite
                    && finite.Ticks <= coverage.StartInclusive)
                {
                    low = middle + 1;
                }
                else
                {
                    high = middle;
                }
            }

            _index = low;
        }

        /// <inheritdoc />
        public void Dispose() => _disposed = true;

        /// <inheritdoc />
        public ValueTask<GraphWindowBatch?> ReadAsync(
            CancellationToken cancellationToken
        )
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            cancellationToken.ThrowIfCancellationRequested();
            _execution.Checkpoint(cancellationToken);

            if (_coverage.IsEmpty
                || _index == _windows.Count
                || (_windows[_index].Start is { } next && next.Ticks >= _coverage.EndExclusive))
            {
                return ValueTask.FromResult<GraphWindowBatch?>(null);
            }

            GraphWindowBatch? batch = null;

            try
            {
                batch = new GraphWindowBatch(_execution, _batchSize);

                while (_index < _windows.Count
                    && batch.Count < _batchSize)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    _execution.Checkpoint(cancellationToken);
                    var start = _windows[_index].Start;
                    var end = _windows[_index].End;

                    if (start is { } first
                        && first.Ticks >= _coverage.EndExclusive)
                    {
                        break;
                    }

                    var clippedStart = start is { } lower
                        ? Math.Max(lower.Ticks, _coverage.StartInclusive)
                        : _coverage.StartInclusive;

                    var clippedEnd = end is { } upper
                        ? Math.Min(upper.Ticks, _coverage.EndExclusive)
                        : _coverage.EndExclusive;

                    if (clippedStart < clippedEnd)
                    {
                        batch.Append(clippedStart, clippedEnd);
                    }

                    _index++;
                }

                return ValueTask.FromResult<GraphWindowBatch?>(batch);
            }
            catch (Exception primary)
            {
                GraphReadCleanup.Throw(GraphReadCleanup.Capture(batch, primary));

                throw;
            }
        }

        public ValueTask DisposeAsync()
        {
            Dispose();

            return ValueTask.CompletedTask;
        }
    }
}
