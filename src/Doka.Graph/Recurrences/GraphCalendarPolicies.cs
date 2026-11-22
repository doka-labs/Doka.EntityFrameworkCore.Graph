namespace Doka.Graph;

/// <summary>Selects the explicit response to a local clock gap.</summary>
[PublicAPI]
public enum GraphClockGap
{
    /// <summary>No strategy has been selected; preparation rejects this value.</summary>
    Unspecified,

    /// <summary>Omits the logical occurrence that needs this local boundary.</summary>
    SkipOccurrence,

    /// <summary>Shifts once by the actual gap width and resolves that replacement.</summary>
    ShiftForward,

    /// <summary>Uses the first real clock instant after the gap.</summary>
    FirstValidAfter,

    /// <summary>Reports the required nonexistent local time as a calendar failure.</summary>
    Error,
}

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

/// <summary>Selects the permitted pairing of explicitly retained fold boundaries.</summary>
[PublicAPI]
public enum GraphBoundaryPairing
{
    /// <summary>No pairing has been selected; a required pairing rejects this value.</summary>
    Unspecified,

    /// <summary>Uses the earliest selected start and the latest selected end.</summary>
    Outer,

    /// <summary>Pairs UTC-ranked boundaries, sharing a unique boundary with both partners.</summary>
    Corresponding,
}

/// <summary>Selects the response to an empty or reversed generated calendar window.</summary>
[PublicAPI]
public enum GraphGeneratedWindowPolicy
{
    /// <summary>No policy has been selected; preparation rejects this value.</summary>
    Unspecified,

    /// <summary>Omits only the unusable selected window partner.</summary>
    SkipOccurrence,

    /// <summary>Reports an unusable selected window while preserving its distinct reason.</summary>
    Error,
}

/// <summary>Selects the response to a requested day absent from a target month or year.</summary>
[PublicAPI]
public enum GraphMissingDay
{
    /// <summary>No strategy has been selected; applicable patterns reject this value.</summary>
    Unspecified,

    /// <summary>Skips that pattern position without changing the next position's phase.</summary>
    Skip,

    /// <summary>Uses the last valid day without changing the originally requested day.</summary>
    LastDay,

    /// <summary>Reports the required absent day as a calendar failure.</summary>
    Error,
}
