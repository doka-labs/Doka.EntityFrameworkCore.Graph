namespace Doka.Graph.Tests;

/// <summary>Reopens immutable true literal windows for any demand order without flattening recurrence.</summary>
internal sealed class JourneyLiteralAvailability : IGraphJourneyAvailabilitySource
{
    private readonly GraphJourneyTemporalRange[] _windows;

    internal JourneyLiteralAvailability(
        ReadOnlySpan<GraphJourneyTemporalRange> windows
    )
    {
        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        _windows = windows.ToArray();
    }

    internal int OpenCalls { get; private set; }

    internal int LiveCursors { get; private set; }

    public bool IsUnbounded => _windows is [{ IsUnbounded: true }];

    public ValueTask<IGraphJourneyAvailabilityCursor> OpenAsync(
        GraphTickRange demand,
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    )
    {
        execution.Checkpoint(cancellationToken);
        OpenCalls++;
        LiveCursors++;

        return ValueTask.FromResult<IGraphJourneyAvailabilityCursor>(new Cursor(this, demand, execution));
    }

    private sealed class Cursor : IGraphJourneyAvailabilityCursor
    {
        private readonly GraphTickRange _demand;
        private readonly GraphExecutionScope _execution;
        private readonly JourneyLiteralAvailability _owner;
        private bool _disposed;
        private bool _omittedFuture;
        private int _position;

        internal Cursor(
            JourneyLiteralAvailability owner,
            GraphTickRange demand,
            GraphExecutionScope execution
        )
        {
            _owner = owner;
            _demand = demand;
            _execution = execution;
            Coverage = new GraphJourneyTemporalCoverage(demand, demand.StartInclusive, false);
        }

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
                while (_position < _owner._windows.Length)
                {
                    _execution.Checkpoint(cancellationToken);
                    var window = _owner._windows[_position++];

                    if (!window.Overlaps(_demand))
                    {
                        _omittedFuture |= window.EndExclusive is not { } end || end > _demand.EndExclusive;

                        continue;
                    }

                    batch ??= new GraphJourneyWindowBatch(_execution, maximumWindows);
                    batch.Append(window.StartInclusive, window.EndExclusive);

                    if (batch.Count == maximumWindows)
                    {
                        break;
                    }
                }

                if (_position == _owner._windows.Length)
                {
                    Coverage = new GraphJourneyTemporalCoverage(_demand, _demand.EndExclusive, true, !_omittedFuture);
                }

                return ValueTask.FromResult(batch);
            }
            catch
            {
                batch?.Dispose();

                throw;
            }
        }

        public ValueTask DisposeAsync()
        {
            if (!_disposed)
            {
                _disposed = true;
                _owner.LiveCursors--;
            }

            return ValueTask.CompletedTask;
        }
    }
}
