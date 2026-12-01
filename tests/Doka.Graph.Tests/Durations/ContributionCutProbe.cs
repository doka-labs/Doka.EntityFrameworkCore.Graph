namespace Doka.Graph.Tests;

/// <summary>Provides deliberate raw order, source incompleteness and original failure objects.</summary>
internal sealed class ContributionCutProbe : IGraphJourneyAvailabilitySource
{
    private readonly GraphJourneyTemporalRange[] _rows;

    internal ContributionCutProbe(
        GraphJourneyTemporalRange[] rows
    )
    {
        _rows = rows;
    }

    internal Exception? ReadFailure { get; init; }

    internal Exception? DisposeFailure { get; init; }

    internal Action? BeforeEof { get; init; }

    internal TaskCompletionSource? ReadGate { get; init; }

    internal bool ReadStarted { get; private set; }

    internal bool Complete { get; init; } = true;

    internal int DisposeCalls { get; private set; }

    public bool IsUnbounded => false;

    public ValueTask<IGraphJourneyAvailabilityCursor> OpenAsync(
        GraphTickRange demand,
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    ) => ValueTask.FromResult<IGraphJourneyAvailabilityCursor>(new Cursor(this, demand, execution));

    private sealed class Cursor : IGraphJourneyAvailabilityCursor
    {
        private readonly GraphTickRange _demand;
        private readonly GraphExecutionScope _execution;
        private readonly ContributionCutProbe _owner;
        private bool _disposed;
        private int _position;

        internal Cursor(
            ContributionCutProbe owner,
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

        public async ValueTask<GraphJourneyWindowBatch?> ReadAsync(
            int maximumWindows,
            CancellationToken cancellationToken
        )
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _owner.ReadStarted = true;

            if (_owner.ReadGate is { } gate)
            {
                await gate
                    .Task
                    .WaitAsync(cancellationToken)
                    .ConfigureAwait(false);
            }

            if (_owner.ReadFailure is { } primary)
            {
                throw primary;
            }

            if (_position == _owner._rows.Length)
            {
                _owner.BeforeEof?.Invoke();
                Coverage = new GraphJourneyTemporalCoverage(
                    _demand,
                    _owner.Complete
                        ? _demand.EndExclusive
                        : _demand.StartInclusive,
                    _owner.Complete);

                return null;
            }

            var batch = new GraphJourneyWindowBatch(_execution, 1);

            try
            {
                var row = _owner._rows[_position++];
                batch.Append(row.StartInclusive, row.EndExclusive);

                return batch;
            }
            catch
            {
                batch.Dispose();

                throw;
            }
        }

        public ValueTask DisposeAsync()
        {
            if (!_disposed)
            {
                _disposed = true;
                _owner.DisposeCalls++;

                if (_owner.DisposeFailure is { } cleanup)
                {
                    throw cleanup;
                }
            }

            return ValueTask.CompletedTask;
        }
    }
}
