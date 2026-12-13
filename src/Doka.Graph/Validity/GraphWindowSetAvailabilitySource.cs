namespace Doka.Graph;

/// <summary>Adapts immutable finite availability without clipping its true bounds to a demand.</summary>
internal sealed class GraphWindowSetAvailabilitySource : IGraphJourneyAvailabilitySource
{
    private readonly GraphWindowSet _windows;

    internal GraphWindowSetAvailabilitySource(
        GraphWindowSet windows
    )
    {
        _windows = windows;
    }

    public bool IsUnbounded => _windows is [{ Start: null, End: null }];

    public ValueTask<IGraphJourneyAvailabilityCursor> OpenAsync(
        GraphTickRange demand,
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    )
    {
        execution.Checkpoint(cancellationToken);

        return ValueTask.FromResult<IGraphJourneyAvailabilityCursor>(new Cursor(_windows, demand, execution));
    }

    /// <summary>Proves that delaying a usable instant through the inclusive deadline keeps it usable.</summary>
    internal bool RemainsOpenThrough(
        DateTime deadline
    ) => _windows is [] or [{ End: null }]
        || (_windows is [{ End: { } end }] && end > deadline);

    private sealed class Cursor : IGraphJourneyAvailabilityCursor, IDisposable
    {
        private readonly GraphTickRange _demand;
        private readonly GraphExecutionScope _execution;
        private readonly GraphWindowSet _windows;
        private bool _disposed;
        private int _index;

        internal Cursor(
            GraphWindowSet windows,
            GraphTickRange demand,
            GraphExecutionScope execution
        )
        {
            _windows = windows;
            _demand = demand;
            _execution = execution;
            var low = 0;
            var high = windows.Count;

            while (low < high)
            {
                var middle = low + (high - low) / 2;

                if (windows[middle].End is { } end
                    && end.Ticks <= demand.StartInclusive)
                {
                    low = middle + 1;
                }
                else
                {
                    high = middle;
                }
            }

            _index = low;
            Coverage = new GraphJourneyTemporalCoverage(demand, demand.StartInclusive, false);
        }

        public void Dispose() => _disposed = true;

        public GraphJourneyTemporalCoverage Coverage { get; private set; }

        public ValueTask<GraphJourneyWindowBatch?> ReadAsync(
            int maximumWindows,
            CancellationToken cancellationToken
        )
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumWindows);
            _execution.Checkpoint(cancellationToken);
            GraphJourneyWindowBatch? batch = null;

            try
            {
                if (Coverage.IsComplete)
                {
                    return ValueTask.FromResult<GraphJourneyWindowBatch?>(null);
                }

                while (_index < _windows.Count)
                {
                    _execution.Checkpoint(cancellationToken);
                    var window = _windows[_index];

                    if (_demand.IsEmpty
                        || (window.Start is { } start && start.Ticks >= _demand.EndExclusive))
                    {
                        break;
                    }

                    _index++;

                    if (window.End is { } end
                        && end.Ticks <= _demand.StartInclusive)
                    {
                        continue;
                    }

                    batch ??= new GraphJourneyWindowBatch(_execution, maximumWindows);
                    batch.Append(window.Start?.Ticks, window.End?.Ticks);
                    _execution.Observations?.RecordWork(GraphObservationMetric.AvailabilityWindowsScanned);

                    if (batch.Count == maximumWindows)
                    {
                        break;
                    }
                }

                var exhausted = _index == _windows.Count;
                var complete = exhausted
                    || _demand.IsEmpty
                    || (_windows[_index].Start is { } next
                        && next.Ticks >= _demand.EndExclusive);

                var proven = complete
                    ? _demand.EndExclusive
                    : Math.Max(
                        _demand.StartInclusive,
                        Math.Min(
                            _demand.EndExclusive,
                            _windows[_index].Start?.Ticks ?? _demand.StartInclusive));

                Coverage = new GraphJourneyTemporalCoverage(_demand, proven, complete, exhausted);

                return ValueTask.FromResult(batch);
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
