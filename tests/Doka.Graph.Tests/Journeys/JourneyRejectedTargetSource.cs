namespace Doka.Graph.Tests;

/// <summary>Supplies bounded rejected domains for actual scheduling and ownership-turn controls.</summary>
internal sealed class JourneyRejectedTargetSource : IGraphJourneyAvailabilitySource
{
    private readonly int _rowCount;

    internal JourneyRejectedTargetSource(
        int rowCount = 128
    )
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(rowCount);
        _rowCount = rowCount;
    }

    internal int ReadCalls { get; private set; }

    internal int LiveCursors { get; private set; }

    public bool IsUnbounded => false;

    public ValueTask<IGraphJourneyAvailabilityCursor> OpenAsync(
        GraphTickRange demand,
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    )
    {
        execution.Checkpoint(cancellationToken);
        LiveCursors++;

        return ValueTask.FromResult<IGraphJourneyAvailabilityCursor>(new Cursor(this, demand, execution));
    }

    private sealed class Cursor : IGraphJourneyAvailabilityCursor
    {
        private readonly GraphTickRange _demand;
        private readonly GraphExecutionScope _execution;
        private readonly JourneyRejectedTargetSource _owner;

        private bool _disposed;
        private int _position;

        public Cursor(
            JourneyRejectedTargetSource owner,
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
            _execution.Checkpoint(cancellationToken);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumWindows);
            _owner.ReadCalls++;
            var count = Math.Min(maximumWindows, _owner._rowCount - _position);

            if (count == 0)
            {
                Coverage = new GraphJourneyTemporalCoverage(_demand, _demand.EndExclusive, true);

                return ValueTask.FromResult<GraphJourneyWindowBatch?>(null);
            }

            var batch = new GraphJourneyWindowBatch(_execution, count);

            try
            {
                for (var index = 0; index < count; index++)
                {
                    batch.Append(0, 1);
                    _position++;
                }

                var complete = _position == _owner._rowCount;
                Coverage = new GraphJourneyTemporalCoverage(
                    _demand,
                    complete
                        ? _demand.EndExclusive
                        : _demand.StartInclusive,
                    complete);

                return ValueTask.FromResult<GraphJourneyWindowBatch?>(batch);
            }
            catch (Exception primary)
            {
                GraphReadCleanup.Throw(GraphReadCleanup.Capture(batch, primary));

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
