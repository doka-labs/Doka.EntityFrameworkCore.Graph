namespace Doka.Graph;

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
