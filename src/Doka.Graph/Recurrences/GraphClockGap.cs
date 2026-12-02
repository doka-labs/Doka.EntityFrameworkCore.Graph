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
