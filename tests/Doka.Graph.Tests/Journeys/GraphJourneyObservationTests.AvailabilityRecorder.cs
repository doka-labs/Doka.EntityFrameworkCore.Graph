namespace Doka.Graph.Tests;

public sealed partial class GraphJourneyObservationTests
{
    /// <summary>Delegates real source batches and coverage while recording only actual call values.</summary>
    private sealed class AvailabilityRecorder : IGraphJourneyAvailabilitySource
    {
        private readonly IGraphJourneyAvailabilitySource _inner;

        public AvailabilityRecorder(
            IGraphJourneyAvailabilitySource inner
        )
        {
            _inner = inner;
        }

        internal int OpenCalls { get; private set; }
        internal int ReadCalls { get; private set; }
        internal int RowsReturned { get; private set; }
        internal int LiveCursors { get; private set; }
        internal int DedicatedTailOpens { get; private set; }
        internal GraphJourneyTemporalCoverage LastCoverage { get; private set; }

        /// <inheritdoc />
        public bool IsUnbounded => _inner.IsUnbounded;

        /// <inheritdoc />
        public async ValueTask<IGraphJourneyAvailabilityCursor> OpenAsync(
            GraphTickRange demand,
            GraphExecutionScope execution,
            CancellationToken cancellationToken
        )
        {
            OpenCalls++;

            if (demand == new GraphTickRange(DateTime.MaxValue.Ticks, GraphTickRange.MaximumExclusive))
            {
                DedicatedTailOpens++;
            }

            var cursor = await _inner.OpenAsync(demand, execution, cancellationToken);
            LiveCursors++;

            return new Cursor(this, cursor);
        }

        private sealed class Cursor : IGraphJourneyAvailabilityCursor
        {
            private readonly IGraphJourneyAvailabilityCursor _inner;
            private readonly AvailabilityRecorder _owner;

            private bool _disposed;

            public Cursor(
                AvailabilityRecorder owner,
                IGraphJourneyAvailabilityCursor inner
            )
            {
                _owner = owner;
                _inner = inner;
            }

            /// <inheritdoc />
            public GraphJourneyTemporalCoverage Coverage => _inner.Coverage;

            /// <inheritdoc />
            public async ValueTask<GraphJourneyWindowBatch?> ReadAsync(
                int maximumWindows,
                CancellationToken cancellationToken
            )
            {
                _owner.ReadCalls++;
                var batch = await _inner.ReadAsync(maximumWindows, cancellationToken);
                _owner.RowsReturned += batch?.Count ?? 0;
                _owner.LastCoverage = _inner.Coverage;

                return batch;
            }

            /// <inheritdoc />
            public async ValueTask DisposeAsync()
            {
                if (_disposed)
                {
                    return;
                }

                _disposed = true;

                try
                {
                    await _inner.DisposeAsync();
                }
                finally
                {
                    _owner.LiveCursors--;
                }
            }
        }
    }
}
