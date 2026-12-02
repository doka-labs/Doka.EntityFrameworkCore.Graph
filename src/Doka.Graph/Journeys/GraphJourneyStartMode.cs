namespace Doka.Graph;

/// <summary>Selects whether the first actual traversal starts exactly at readiness or may start later.</summary>
[PublicAPI]
public enum GraphJourneyStartMode
{
    /// <summary>Require the first actual departure to equal the reference time.</summary>
    Exact,

    /// <summary>Permit a first departure at or after the reference time.</summary>
    AtOrAfter,
}
