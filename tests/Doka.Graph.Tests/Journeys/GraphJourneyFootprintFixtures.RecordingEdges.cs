namespace Doka.Graph.Tests;

internal static partial class GraphJourneyFootprintFixtures
{
    private sealed class RecordingEdges : IGraphJourneyEdgeCursor<string, int>
    {
        private readonly long _cursor;
        private readonly GraphTraversalDirection _direction;
        private readonly IGraphJourneyEdgeCursor<string, int> _inner;
        private readonly Recorder _recorder;
        private readonly Address _source;

        private bool _disposed;

        public RecordingEdges(
            IGraphJourneyEdgeCursor<string, int> inner,
            Recorder recorder,
            Address source,
            long cursor,
            GraphTraversalDirection direction
        )
        {
            _inner = inner;
            _recorder = recorder;
            _source = source;
            _cursor = cursor;
            _direction = direction;
        }

        public async ValueTask<GraphJourneyEdgeBatch<string, int>?> ReadAsync(
            CancellationToken cancellationToken
        )
        {
            var id = _cursor;
            var call = _recorder.Begin(_source, CallStage.Read, null, _direction, 0, ref id);

            try
            {
                var batch = await _inner.ReadAsync(cancellationToken);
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
            var call = _recorder.Begin(_source, CallStage.Cleanup, null, _direction, 0, ref id);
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
