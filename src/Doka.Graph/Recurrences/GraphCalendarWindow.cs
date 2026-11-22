namespace Doka.Graph;

/// <summary>Distinguishes local clock boundaries from a fixed elapsed availability duration.</summary>
[PublicAPI]
public abstract record GraphCalendarWindow
{
    /// <summary>Resolves both local boundaries, with the end's local day explicitly selected.</summary>
    /// <param name="Start">The start clock offset in the half-open local-day range.</param>
    /// <param name="End">The end clock offset in the half-open local-day range.</param>
    /// <param name="EndDayOffset">The nonnegative local-day offset from the occurrence date.</param>
    /// <param name="Pairing">The explicit pairing required when fold selection preserves both boundaries.</param>
    [PublicAPI]
    public sealed record LocalBoundaries(
        TimeSpan Start,
        TimeSpan End,
        int EndDayOffset,
        GraphBoundaryPairing? Pairing = null
    ) : GraphCalendarWindow;

    /// <summary>Resolves a start and adds a positive elapsed duration directly on the UTC axis.</summary>
    /// <param name="Start">The start clock offset in the half-open local-day range.</param>
    /// <param name="Duration">The positive elapsed availability duration, distinct from edge traversal.</param>
    [PublicAPI]
    public sealed record StartWithDuration(
        TimeSpan Start,
        TimeSpan Duration
    ) : GraphCalendarWindow;
}
