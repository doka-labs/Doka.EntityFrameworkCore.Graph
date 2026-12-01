namespace Doka.Graph;

/// <summary>Selects the explicit response to two UTC inverses of one local clock time.</summary>
[PublicAPI]
public enum GraphClockFold
{
    /// <summary>No strategy has been selected; preparation rejects this value.</summary>
    Unspecified,

    /// <summary>Selects the earlier UTC inverse.</summary>
    Earlier,

    /// <summary>Selects the later UTC inverse.</summary>
    Later,

    /// <summary>Preserves both UTC inverses in UTC order.</summary>
    Both,

    /// <summary>Reports the required ambiguous local time as a calendar failure.</summary>
    Error,
}
