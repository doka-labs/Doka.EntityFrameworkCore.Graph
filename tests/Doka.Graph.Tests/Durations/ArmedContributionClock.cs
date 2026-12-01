namespace Doka.Graph.Tests;

internal sealed class ArmedContributionClock : TimeProvider
{
    private long _ticks;
    internal bool Armed { get; set; }

    public override long TimestampFrequency => TimeSpan.TicksPerSecond;

    public override long GetTimestamp() => Armed
        ? ++_ticks
        : 0;
}
