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
