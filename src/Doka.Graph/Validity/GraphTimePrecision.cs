namespace Doka.Graph;

/// <summary>Declares the precision of stored graph time fields independently of request time precision.</summary>
[PublicAPI]
public enum GraphTimePrecision
{
    /// <summary>Preserves every .NET tick, representing 100 nanoseconds.</summary>
    Ticks,

    /// <summary>Stores complete microseconds, each containing ten .NET ticks.</summary>
    Microseconds,
}

/// <summary>Determines how a declared stored precision handles a finer input value.</summary>
[PublicAPI]
public enum GraphTimePrecisionLoss
{
    /// <summary>Uses the preceding representable UTC value without moving a bound later.</summary>
    Floor,

    /// <summary>Rejects a value that cannot be represented exactly at the declared stored precision.</summary>
    Reject,
}
