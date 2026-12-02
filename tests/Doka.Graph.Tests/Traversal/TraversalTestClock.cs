namespace Doka.Graph.Tests;

/// <summary>Supplies deterministic monotonic ticks without sleeps or hardware timing assumptions.</summary>
internal sealed class TraversalTestClock : TimeProvider
{
    private long _timestamp;

    public override long TimestampFrequency => TimeSpan.TicksPerSecond;

    public override long GetTimestamp() => _timestamp;

    internal void Advance(
        long ticks
    ) => _timestamp += ticks;
}
