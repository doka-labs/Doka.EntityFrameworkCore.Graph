namespace Doka.Graph.Tests;

internal static partial class GraphJourneyFootprintFixtures
{
    /// <summary>Records true source calls; only FP07 explicitly caps delegated cut reads to one actual row.</summary>
    private sealed class RecordingAvailability : IGraphJourneyAvailabilitySource
    {
        private readonly FailureControl? _control;
        private readonly IGraphJourneyAvailabilitySource _inner;
        private readonly Recorder _recorder;
        private readonly Address _source;

        public RecordingAvailability(
            IGraphJourneyAvailabilitySource inner,
            Recorder recorder,
            Address source,
            FailureControl? control = null
        )
        {
            _inner = inner;
            _recorder = recorder;
            _source = source;
            _control = control;
        }

        public bool IsUnbounded => _inner.IsUnbounded;

        public async ValueTask<IGraphJourneyAvailabilityCursor> OpenAsync(
            GraphTickRange demand,
            GraphExecutionScope execution,
            CancellationToken cancellationToken
        )
        {
            long cursor = 0;
            var call = _recorder.Begin(_source, CallStage.Open, demand, null, 0, ref cursor);

            try
            {
                var opened = await _inner.OpenAsync(demand, execution, cancellationToken);
                _recorder.Finish(call, _source, CallStage.Open, CallStatus.Success);

                return new AvailabilityCursor(opened, _recorder, _source, demand, cursor, _control);
            }
            catch
            {
                _recorder.Finish(call, _source, CallStage.Open, CallStatus.Failure);

                throw;
            }
        }
    }

    private sealed class RecordingDurations : IGraphDurationContributionSource
    {
        private readonly IGraphDurationContributionSource _inner;
        private readonly Recorder _recorder;
        private readonly Address _source;

        public RecordingDurations(
            IGraphDurationContributionSource inner,
            Recorder recorder,
            Address source
        )
        {
            _inner = inner;
            _recorder = recorder;
            _source = source;
        }

        public async ValueTask<IGraphDurationContributionCursor> OpenAsync(
            GraphTickRange demand,
            GraphExecutionScope execution,
            CancellationToken cancellationToken
        )
        {
            long cursor = 0;
            var call = _recorder.Begin(_source, CallStage.Open, demand, null, 0, ref cursor);

            try
            {
                var opened = await _inner.OpenAsync(demand, execution, cancellationToken);
                _recorder.Finish(call, _source, CallStage.Open, CallStatus.Success);

                return new DurationCursor(opened, _recorder, _source, demand, cursor);
            }
            catch
            {
                _recorder.Finish(call, _source, CallStage.Open, CallStatus.Failure);

                throw;
            }
        }
    }
}
