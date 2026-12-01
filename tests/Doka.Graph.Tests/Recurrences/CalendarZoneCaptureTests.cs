namespace Doka.Graph.Tests;

public sealed partial class CalendarZoneCaptureTests
{
    private static TimeZoneInfo Zone(
        string form
    ) => form switch
    {
        "utc" => TimeZoneInfo.Utc,
        "named" => TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin"),
        "seasonal" or "disabled" => TimeZoneInfo.CreateCustomTimeZone(
            "Capture-" + form,
            TimeSpan.Zero,
            "Capture fixture",
            "Standard",
            "Daylight",
            [Adjustment(2026)],
            disableDaylightSavingTime: form is "disabled"),
        _ => throw new ArgumentOutOfRangeException(nameof(form)),
    };

    private static TimeZoneInfo.AdjustmentRule Adjustment(
        int year
    )
    {
        var start = TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, 2, 0, 0), 3, 29);
        var end = TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, 3, 0, 0), 10, 25);

        return TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(
            new DateTime(year, 1, 1),
            new DateTime(year, 12, 31),
            TimeSpan.FromHours(1),
            start,
            end);
    }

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
