namespace Doka.Graph.Tests;

public sealed partial class GraphJourneyObservationTests
{
    /// <summary>Stops only after actual copied target rows enter the cooperative metadata scan.</summary>
    private sealed class ScanClock : TimeProvider
    {
        private readonly CancellationTokenSource? _cancellation;
        private readonly GraphExecutionObservations _observations;
        private readonly AvailabilityRecorder _target;

        public ScanClock(
            GraphExecutionObservations observations,
            AvailabilityRecorder target,
            CancellationTokenSource? cancellation
        )
        {
            _observations = observations;
            _target = target;
            _cancellation = cancellation;
        }

        internal bool Armed { get; private set; }
        internal bool Triggered { get; private set; }
        internal long BaselineScans { get; private set; }
        internal long InspectionsAtTrigger { get; private set; }
        internal long LastTimestamp { get; private set; }

        /// <inheritdoc />
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        /// <inheritdoc />
        public override long GetTimestamp()
        {
            if (!Triggered)
            {
                // WHY: These owned copies are test-clock overhead. The production loop has no callback,
                // and the separate copy metric prevents128 materializations from masquerading as scans.
                var snapshot = _observations.Capture();
                var inspected = snapshot.Work(GraphObservationMetric.AvailabilityWindowsScanned);

                if (!Armed
                    && _target.RowsReturned == 128
                    && snapshot.Work(GraphObservationMetric.AvailabilityRowsCopied) == 128)
                {
                    Armed = true;
                    BaselineScans = inspected;
                }

                if (Armed && inspected - BaselineScans >= 16)
                {
                    Triggered = true;
                    InspectionsAtTrigger = inspected - BaselineScans;
                    _cancellation?.Cancel();
                }
            }

            LastTimestamp = Triggered && _cancellation is null
                ? 10
                : 0;

            return LastTimestamp;
        }
    }
}
