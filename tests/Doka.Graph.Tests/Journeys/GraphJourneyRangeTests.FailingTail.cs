namespace Doka.Graph.Tests;

public sealed partial class GraphJourneyRangeTests
{
    private sealed class FailingTail : IGraphJourneyAvailabilitySource
    {
        private readonly TailClock _clock;
        private readonly TailFault _fault;

        public FailingTail(
            TailFault fault,
            TailClock clock
        )
        {
            _clock = clock;
            _fault = fault;
            SourceFailure = new InvalidOperationException("Target-tail source failed.");
            CleanupFailure = new FormatException("Target-tail cleanup failed.");
        }

        internal Exception SourceFailure { get; }

        internal Exception CleanupFailure { get; }

        internal GraphBudgetExceededException? BudgetFailure { get; private set; }

        internal int LiveCursors { get; private set; }

        internal int DisposeCalls { get; private set; }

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
            private readonly FailingTail _owner;
            private bool _disposed;

            internal Cursor(
                FailingTail owner,
                GraphTickRange demand,
                GraphExecutionScope execution
            )
            {
                _owner = owner;
                _demand = demand;
                _execution = execution;
                var requested = owner._fault is TailFault.RequestedMismatch
                    ? new GraphTickRange(0, demand.EndExclusive)
                    : demand;

                Coverage = new GraphJourneyTemporalCoverage(requested, requested.StartInclusive, false);
            }

            public GraphJourneyTemporalCoverage Coverage { get; private set; }

            public ValueTask<GraphJourneyWindowBatch?> ReadAsync(
                int maximumWindows,
                CancellationToken cancellationToken
            )
            {
                _execution.Checkpoint(cancellationToken);
                ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumWindows);

                if (_owner._fault is TailFault.SourceError or TailFault.SourceAndCleanup)
                {
                    throw _owner.SourceFailure;
                }

                if (_owner._fault is TailFault.OwnedReadBudget)
                {
                    return ExpireRead(cancellationToken);
                }

                if (_owner._fault is not TailFault.PrematureEof)
                {
                    Coverage = new GraphJourneyTemporalCoverage(_demand, _demand.EndExclusive, true, true);
                }

                return ValueTask.FromResult<GraphJourneyWindowBatch?>(null);
            }

            public ValueTask DisposeAsync()
            {
                if (_disposed)
                {
                    return ValueTask.CompletedTask;
                }

                _disposed = true;
                _owner.LiveCursors--;
                _owner.DisposeCalls++;

                if (_owner._fault is TailFault.SourceAndCleanup)
                {
                    throw _owner.CleanupFailure;
                }

                if (_owner._fault is TailFault.OwnedCleanupBudget)
                {
                    return ExpireCleanup();
                }

                return _owner._fault is TailFault.OwnedAsyncCleanupBudget
                    ? ExpireCleanupAfterYieldAsync()
                    : ValueTask.CompletedTask;
            }

            private ValueTask<GraphJourneyWindowBatch?> ExpireRead(
                CancellationToken cancellationToken
            )
            {
                _owner._clock.Ticks = 1;

                try
                {
                    _execution.Checkpoint(cancellationToken);
                }
                catch (GraphBudgetExceededException failure)
                {
                    _owner.BudgetFailure = failure;

                    throw;
                }

                throw new InvalidOperationException("The actual target-tail read budget did not expire.");
            }

            private ValueTask ExpireCleanup()
            {
                _owner._clock.Ticks = 1;

                try
                {
                    _execution.Checkpoint(TestContext.Current.CancellationToken);
                }
                catch (GraphBudgetExceededException failure)
                {
                    _owner.BudgetFailure = failure;

                    throw;
                }

                throw new InvalidOperationException("The actual target-tail cleanup budget did not expire.");
            }

            private async ValueTask ExpireCleanupAfterYieldAsync()
            {
                await Task.Yield();
                await ExpireCleanup();
            }
        }
    }
}
