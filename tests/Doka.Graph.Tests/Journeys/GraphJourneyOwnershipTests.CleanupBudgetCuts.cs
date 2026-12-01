namespace Doka.Graph.Tests;

public sealed partial class GraphJourneyOwnershipTests
{
    private sealed class CleanupBudgetCuts : IGraphJourneyAvailabilitySource
    {
        private readonly bool _asynchronous;
        private readonly ManualClock _clock;

        public CleanupBudgetCuts(
            ManualClock clock,
            bool asynchronous
        )
        {
            _asynchronous = asynchronous;
            _clock = clock;
        }

        internal GraphBudgetExceededException? Failure { get; private set; }

        internal int DisposeCalls { get; private set; }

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

        private sealed class Cursor
            : IGraphJourneyAvailabilityCursor
        {
            private readonly GraphTickRange _demand;
            private readonly GraphExecutionScope _execution;
            private readonly CleanupBudgetCuts _owner;

            private bool _disposed;

            public Cursor(
                CleanupBudgetCuts owner,
                GraphTickRange demand,
                GraphExecutionScope execution
            )
            {
                _owner = owner;
                _demand = demand;
                _execution = execution;
            }

            public GraphJourneyTemporalCoverage Coverage => new(_demand, _demand.EndExclusive, true);

            public ValueTask<GraphJourneyWindowBatch?> ReadAsync(
                int maximumWindows,
                CancellationToken cancellationToken
            )
            {
                _execution.Checkpoint(cancellationToken);

                return ValueTask.FromResult<GraphJourneyWindowBatch?>(null);
            }

            public ValueTask DisposeAsync()
            {
                if (_disposed)
                {
                    return ValueTask.CompletedTask;
                }

                _disposed = true;
                _owner.DisposeCalls++;
                _owner.LiveCursors--;

                return _owner._asynchronous
                    ? AfterYieldAsync()
                    : ThrowActualStop();
            }

            private async ValueTask AfterYieldAsync()
            {
                await Task.Yield();
                await ThrowActualStop();
            }

            private ValueTask ThrowActualStop()
            {
                _owner._clock.Ticks = 10;

                try
                {
                    _execution.Checkpoint();
                }
                catch (GraphBudgetExceededException failure)
                {
                    _owner.Failure = failure;

                    throw;
                }

                throw new InvalidOperationException("The actual cleanup elapsed boundary was not reached.");
            }
        }
    }
}
