namespace Doka.Graph.Tests;

public sealed partial class GraphJourneyObservationTests
{
    /// <summary>Raises a genuine current-scope acquisition error inside actual source cursor cleanup.</summary>
    private sealed class CleanupBudgetAvailability : IGraphJourneyAvailabilitySource
    {
        private readonly ControlledClock _clock;

        public CleanupBudgetAvailability(
            ControlledClock clock
        )
        {
            _clock = clock;
        }

        internal int LiveCursors { get; private set; }
        internal int DisposeCalls { get; private set; }
        internal GraphBudgetExceededException? Failure { get; private set; }

        /// <inheritdoc />
        public bool IsUnbounded => false;

        /// <inheritdoc />
        public ValueTask<IGraphJourneyAvailabilityCursor> OpenAsync(
            GraphTickRange demand,
            GraphExecutionScope execution,
            CancellationToken cancellationToken
        )
        {
            execution.Checkpoint(cancellationToken);
            LiveCursors++;

            return ValueTask.FromResult<IGraphJourneyAvailabilityCursor>(new Cursor(this, _clock, demand, execution));
        }

        private sealed class Cursor : IGraphJourneyAvailabilityCursor
        {
            private readonly ControlledClock _clock;
            private readonly GraphTickRange _demand;
            private readonly GraphExecutionScope _execution;
            private readonly CleanupBudgetAvailability _owner;

            private bool _disposed;

            public Cursor(
                CleanupBudgetAvailability owner,
                ControlledClock clock,
                GraphTickRange demand,
                GraphExecutionScope execution
            )
            {
                _owner = owner;
                _clock = clock;
                _demand = demand;
                _execution = execution;
            }

            /// <inheritdoc />
            public GraphJourneyTemporalCoverage Coverage => new(_demand, _demand.EndExclusive, true, true);

            /// <inheritdoc />
            public ValueTask<GraphJourneyWindowBatch?> ReadAsync(
                int maximumWindows,
                CancellationToken cancellationToken
            )
            {
                _execution.Checkpoint(cancellationToken);
                ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumWindows);

                return ValueTask.FromResult<GraphJourneyWindowBatch?>(null);
            }

            /// <inheritdoc />
            public ValueTask DisposeAsync()
            {
                if (_disposed)
                {
                    return ValueTask.CompletedTask;
                }

                _disposed = true;
                _owner.DisposeCalls++;
                _owner.LiveCursors--;
                _clock.Ticks = 10;

                try
                {
                    // WHY: A real denied acquisition supplies this scope's identity. No exception is
                    // forged, no budget is padded, and a denied reservation owns no compensating record.
                    _execution.Retain(1, GraphRetainedRole.SourceCursor);
                }
                catch (GraphBudgetExceededException failure)
                {
                    _owner.Failure = failure;

                    throw;
                }

                _execution.Release(1, GraphRetainedRole.SourceCursor);

                return ValueTask.CompletedTask;
            }
        }
    }
}
