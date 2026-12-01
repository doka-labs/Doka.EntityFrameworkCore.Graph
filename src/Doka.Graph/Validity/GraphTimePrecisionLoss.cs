namespace Doka.Graph;

/// <summary>Determines how a declared stored precision handles a finer input value.</summary>
[PublicAPI]
public enum GraphTimePrecisionLoss
{
    /// <summary>Uses the preceding representable UTC value without moving a bound later.</summary>
    Floor,

    /// <summary>Rejects a value that cannot be represented exactly at the declared stored precision.</summary>
    Reject,
}
