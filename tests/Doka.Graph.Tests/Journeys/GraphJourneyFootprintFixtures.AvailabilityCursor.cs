namespace Doka.Graph.Tests;

internal static partial class GraphJourneyFootprintFixtures
{
    private sealed class AvailabilityCursor : IGraphJourneyAvailabilityCursor
    {
        private readonly FailureControl? _control;
        private readonly long _cursor;
        private readonly GraphTickRange _demand;
        private readonly IGraphJourneyAvailabilityCursor _inner;
        private readonly Recorder _recorder;
        private readonly Address _source;

        private bool _disposed;
        private int _reads;

        public AvailabilityCursor(
            IGraphJourneyAvailabilityCursor inner,
            Recorder recorder,
            Address source,
            GraphTickRange demand,
            long cursor,
            FailureControl? control
        )
        {
            _inner = inner;
            _recorder = recorder;
            _source = source;
            _demand = demand;
            _cursor = cursor;
            _control = control;
        }

        public GraphJourneyTemporalCoverage Coverage => _inner.Coverage;

        public async ValueTask<GraphJourneyWindowBatch?> ReadAsync(
            int maximumWindows,
            CancellationToken cancellationToken
        )
        {
            var id = _cursor;
            var call = _recorder.Begin(_source, CallStage.Read, _demand, null, maximumWindows, ref id);

            try
            {
                if (++_reads == 2
                    && _control is not null)
                {
                    await _control.BeforeSecondReadAsync(cancellationToken);
                }

                var delegated = _control is null
                    ? maximumWindows
                    : Math.Min(1, maximumWindows);

                _recorder.Delegating(call, delegated);
                var batch = await _inner.ReadAsync(delegated, cancellationToken);
                _recorder.Finish(
                    call,
                    _source,
                    CallStage.Read,
                    batch is null
                        ? CallStatus.Eof
                        : CallStatus.Success,
                    batch?.Count ?? 0);

                return batch;
            }
            catch
            {
                _recorder.Finish(call, _source, CallStage.Read, CallStatus.Failure);

                throw;
            }
        }

        public async ValueTask DisposeAsync()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            var id = _cursor;
            var call = _recorder.Begin(_source, CallStage.Cleanup, _demand, null, 0, ref id);
            Exception? failure = null;

            try
            {
                await _inner.DisposeAsync();
            }
            catch (Exception cleanup)
            {
                failure = cleanup;
            }

            if (_control?.ClaimCleanupFailure() is { } marker)
            {
                failure = GraphReadCleanup.Combine(failure, marker);
            }

            _recorder.Finish(
                call,
                _source,
                CallStage.Cleanup,
                failure is null
                    ? CallStatus.Success
                    : CallStatus.Failure);

            GraphReadCleanup.Throw(failure);
        }
    }
}
