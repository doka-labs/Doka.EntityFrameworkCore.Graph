namespace Doka.Graph.Tests;

public sealed partial class GraphJourneyRangeTests
{
    /// <summary>Records actual demands while returning the truthful literal producer's unchanged real cursor.</summary>
    private sealed class RecordingAvailability : IGraphJourneyAvailabilitySource
    {
        private readonly JourneyLiteralAvailability _inner;

        internal RecordingAvailability() : this([new GraphJourneyTemporalRange(0, GraphTickRange.MaximumExclusive)]) { }

        internal RecordingAvailability(
            ReadOnlySpan<GraphJourneyTemporalRange> windows
        )
        {
            _inner = new JourneyLiteralAvailability(windows);
        }

        internal List<GraphTickRange> Demands { get; } = [];

        internal int OpenCalls => _inner.OpenCalls;

        internal int LiveCursors => _inner.LiveCursors;

        internal int OrdinaryOpenCalls => OpenCalls - DedicatedTailOpenCalls;

        internal int DedicatedTailOpenCalls
        {
            get
            {
                var count = 0;

                // WHY: Count complete maximal-tick tail demands directly in the indexed recording.
                // ReSharper disable once ForCanBeConvertedToForeach
                // ReSharper disable once LoopCanBeConvertedToQuery
                for (var index = 0; index < Demands.Count; index++)
                {
                    var demand = Demands[index];

                    if (demand.StartInclusive == DateTime.MaxValue.Ticks
                        && demand.EndExclusive == GraphTickRange.MaximumExclusive)
                    {
                        count++;
                    }
                }

                return count;
            }
        }

        /// <inheritdoc />
        public bool IsUnbounded => _inner.IsUnbounded;

        /// <inheritdoc />
        public ValueTask<IGraphJourneyAvailabilityCursor> OpenAsync(
            GraphTickRange demand,
            GraphExecutionScope execution,
            CancellationToken cancellationToken
        )
        {
            Demands.Add(demand);

            return _inner.OpenAsync(demand, execution, cancellationToken);
        }
    }
}
