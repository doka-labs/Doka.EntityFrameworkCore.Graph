namespace Doka.Graph.Tests;

public sealed partial class GraphJourneyRangeTests
{
    /// <summary>Hands off its complete finite true tail rather than filtering away future domains.</summary>
    private sealed class QualifiedTail : IGraphJourneyAvailabilitySource
    {
        private readonly bool _partialCertificate;
        private readonly int _rowsPerRead;
        private readonly GraphJourneyTemporalRange[] _windows;

        internal QualifiedTail(
            ReadOnlySpan<GraphJourneyTemporalRange> windows,
            int rowsPerRead = 128,
            bool partialCertificate = false
        )
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(rowsPerRead);

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            _windows = windows.ToArray();
            _rowsPerRead = rowsPerRead;
            _partialCertificate = partialCertificate;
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
            private readonly QualifiedTail _owner;

            private bool _disposed;
            private int _position;

            public Cursor(
                QualifiedTail owner,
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
                var count = Math.Min(Math.Min(maximumWindows, _owner._rowsPerRead), _owner._windows.Length - _position);

                if (count == 0)
                {
                    Coverage = new GraphJourneyTemporalCoverage(_demand, _demand.EndExclusive, true, true);

                    return ValueTask.FromResult<GraphJourneyWindowBatch?>(null);
                }

                var batch = new GraphJourneyWindowBatch(_execution, count);

                try
                {
                    for (var index = 0; index < count; index++)
                    {
                        _execution.Checkpoint(cancellationToken);
                        var row = _owner._windows[_position++];
                        batch.Append(row.StartInclusive, row.EndExclusive);
                    }

                    var complete = _position == _owner._windows.Length;
                    Coverage = new GraphJourneyTemporalCoverage(
                        _demand,
                        complete || _owner._partialCertificate
                            ? _demand.EndExclusive
                            : _demand.StartInclusive,
                        complete,
                        complete || _owner._partialCertificate);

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
}
