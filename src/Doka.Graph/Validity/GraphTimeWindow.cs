namespace Doka.Graph;

/// <summary>Supplies the inclusive start and exclusive end of an availability interval.</summary>
/// <param name="Start">The inclusive lower bound, or null for an explicitly unbounded lower side.</param>
/// <param name="End">The exclusive upper bound, or null for an explicitly unbounded upper side.</param>
/// <remarks>
/// This input value does not interpret time kinds or validate ordering. A time policy normalizes
/// each interval before it enters a canonical window set. The default value is fully unbounded,
/// not an empty interval, an omitted mutation field, or an unknown date.
/// </remarks>
[PublicAPI]
public readonly record struct GraphTimeWindow(
    DateTime? Start,
    DateTime? End
);
