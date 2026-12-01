namespace Doka.Graph.Tests;

internal static partial class GraphJourneyFootprintFixtures
{
    private sealed class DurationCursor : IGraphDurationContributionCursor
    {
        private readonly long _cursor;
        private readonly GraphTickRange _demand;
        private readonly IGraphDurationContributionCursor _inner;
        private readonly Recorder _recorder;
        private readonly Address _source;

        private bool _disposed;

        public DurationCursor(
            IGraphDurationContributionCursor inner,
            Recorder recorder,
            Address source,
            GraphTickRange demand,
            long cursor
        )
        {
            _inner = inner;
            _recorder = recorder;
            _source = source;
            _demand = demand;
            _cursor = cursor;
        }

        public GraphJourneyTemporalCoverage Coverage => _inner.Coverage;

        public async ValueTask<GraphDurationContributionBatch?> ReadAsync(
            int maximumContributions,
            CancellationToken cancellationToken
        )
        {
            var id = _cursor;
            var call = _recorder.Begin(_source, CallStage.Read, _demand, null, maximumContributions, ref id);

            try
            {
                _recorder.Delegating(call, maximumContributions);
                var batch = await _inner.ReadAsync(maximumContributions, cancellationToken);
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
