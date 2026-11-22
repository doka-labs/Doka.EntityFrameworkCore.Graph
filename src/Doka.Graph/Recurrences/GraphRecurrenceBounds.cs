namespace Doka.Graph;

/// <summary>Supplies independent limits on a recurrence's selected occurrences and availability contribution.</summary>
/// <param name="OccurrenceCount">The positive valid-occurrence prefix length, or null for no count bound.</param>
/// <param name="LastWindowStartUtc">The inclusive upper bound on an original window's UTC start.</param>
/// <param name="AvailabilityEndUtc">The exclusive upper bound on this rule's availability contribution.</param>
/// <remarks>
/// Count is selected before start filtering, end clipping and rule-owned exceptions. Removed or clipped
/// occurrences are not replaced. These bounds do not constrain another source contributing to the same edge.
/// </remarks>
[PublicAPI]
public readonly record struct GraphRecurrenceBounds(
    long? OccurrenceCount,
    DateTime? LastWindowStartUtc,
    DateTime? AvailabilityEndUtc
);
