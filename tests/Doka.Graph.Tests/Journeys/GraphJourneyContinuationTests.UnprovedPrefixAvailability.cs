namespace Doka.Graph.Tests;

public sealed partial class GraphJourneyContinuationTests
{
    private sealed class UnprovedPrefixAvailability : IGraphJourneyAvailabilitySource
    {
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
            private readonly UnprovedPrefixAvailability _owner;

            private bool _disposed;

            public Cursor(
                UnprovedPrefixAvailability owner,
                GraphTickRange demand,
                GraphExecutionScope execution
            )
            {
                _owner = owner;
                _demand = demand;
                _execution = execution;
            }

            public GraphJourneyTemporalCoverage Coverage => new(_demand, _demand.StartInclusive, false);

            public ValueTask<GraphJourneyWindowBatch?> ReadAsync(
                int maximumWindows,
                CancellationToken cancellationToken
            )
            {
                _execution.Checkpoint(cancellationToken);

                if (_owner.ReadCalls++ != 0)
                {
                    throw new InvalidOperationException("An unproved optional bound must fall back.");
                }

                var batch = new GraphJourneyWindowBatch(_execution, 1);
                batch.Append(20 * Second, 21 * Second);

                return ValueTask.FromResult<GraphJourneyWindowBatch?>(batch);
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
