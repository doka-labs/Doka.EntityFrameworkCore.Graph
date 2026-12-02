namespace Doka.Graph.Tests;

public sealed partial class CalendarOwnershipTests
{
    private sealed class CountingClock : TimeProvider
    {
        private long _ticks;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => _ticks++;
    }

    private sealed class CancellationClock : TimeProvider
    {
        private readonly int _cancelAt;
        private readonly CancellationTokenSource _cancellation;

        public CancellationClock(
            CancellationTokenSource cancellation,
            int cancelAt
        )
        {
            _cancellation = cancellation;
            _cancelAt = cancelAt;
        }

        internal int Reads { get; private set; }

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp()
        {
            Reads++;

            if (Reads == _cancelAt)
            {
                _cancellation.Cancel();
            }

            return 0;
        }
    }
}
