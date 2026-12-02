namespace Doka.Graph.Tests;

public sealed partial class GraphJourneyContinuationTests
{
    private sealed class FirstReadOnlyAvailability
        : IGraphJourneyAvailabilitySource
    {
        private readonly IGraphJourneyAvailabilitySource _inner;

        public FirstReadOnlyAvailability(
            IGraphJourneyAvailabilitySource inner
        )
        {
            _inner = inner;
        }

        internal int ReadCalls { get; private set; }
        internal int LiveCursors { get; private set; }
        internal bool IncompleteObserved { get; private set; }
        internal GraphTickRange? LastDemand { get; private set; }
        public bool IsUnbounded => _inner.IsUnbounded;

        public async ValueTask<IGraphJourneyAvailabilityCursor> OpenAsync(
            GraphTickRange demand,
            GraphExecutionScope execution,
            CancellationToken cancellationToken
        )
        {
            var cursor = await _inner.OpenAsync(demand, execution, cancellationToken);
            LastDemand = demand;
            LiveCursors++;

            return new Cursor(this, cursor);
        }

        private sealed class Cursor
            : IGraphJourneyAvailabilityCursor
        {
            private readonly IGraphJourneyAvailabilityCursor _innerCursor;
            private readonly FirstReadOnlyAvailability _owner;

            private bool _disposed;
            private bool _read;

            public Cursor(
                FirstReadOnlyAvailability owner,
                IGraphJourneyAvailabilityCursor innerCursor
            )
            {
                _owner = owner;
                _innerCursor = innerCursor;
            }

            public GraphJourneyTemporalCoverage Coverage => _innerCursor.Coverage;

            public async ValueTask<GraphJourneyWindowBatch?> ReadAsync(
                int maximumWindows,
                CancellationToken cancellationToken
            )
            {
                if (_read)
                {
                    throw new InvalidOperationException("The earliest certified prefix needs no future refill.");
                }

                _read = true;
                _owner.ReadCalls++;
                var batch = await _innerCursor.ReadAsync(maximumWindows, cancellationToken);
                _owner.IncompleteObserved |= !Coverage.IsComplete;

                return batch;
            }

            public async ValueTask DisposeAsync()
            {
                if (!_disposed)
                {
                    _disposed = true;
                    _owner.LiveCursors--;
                    await _innerCursor.DisposeAsync();
                }
            }
        }
    }
}
