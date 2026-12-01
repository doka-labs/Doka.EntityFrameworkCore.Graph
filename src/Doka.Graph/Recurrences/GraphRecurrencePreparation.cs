namespace Doka.Graph;

/// <summary>Normalizes rule data without retaining a host context, converter or exception reader.</summary>
internal static class GraphRecurrencePreparation
{
    /// <summary>Prepares the declared UTC rule and normalizes each stored external field exactly once.</summary>
    internal static PreparedGraphRecurrence Prepare(
        GraphRecurrence rule,
        GraphTimePolicy? policy = null
    )
    {
        ArgumentNullException.ThrowIfNull(rule);
        var effective = policy ?? GraphTimePolicy.Ticks;

        if (rule is not GraphRecurrence.UtcPeriodic periodic)
        {
            throw new GraphRecurrenceException(
                GraphRecurrenceFailureReason.UnsupportedRule,
                "The recurrence form is not supported by this preparation.",
                nameof(rule));
        }

        if (periodic.Period.Ticks <= 0)
        {
            throw new GraphRecurrenceException(
                GraphRecurrenceFailureReason.InvalidPeriod,
                "A UTC recurrence period must be positive.",
                nameof(rule));
        }

        GraphRecurrenceContribution.ValidateCount(periodic.Bounds.OccurrenceCount);
        var first = effective.NormalizeWindow(periodic.FirstWindow);
        var bounds = NormalizeBounds(periodic.Bounds, effective);

        return new PreparedGraphRecurrence(first, periodic.Period.Ticks, bounds);
    }

    /// <summary>Prepares an explicitly typed calendar without reactivating an already owned zone snapshot.</summary>
    internal static PreparedCalendarRecurrence Prepare(
        GraphRecurrence.Calendar rule,
        CalendarZoneSnapshot zone,
        GraphTimePolicy? policy = null
    ) => CalendarRecurrencePreparation.Prepare(rule, zone, policy);

    /// <summary>Owns Count and stored UTC bound normalization for both actual recurrence forms.</summary>
    internal static GraphRecurrenceBounds NormalizeBounds(
        GraphRecurrenceBounds bounds,
        GraphTimePolicy effective
    )
    {
        GraphRecurrenceContribution.ValidateCount(bounds.OccurrenceCount);
        var lastStart = bounds.LastWindowStartUtc is { } start
            ? effective.NormalizeStored(start)
            : (DateTime?)null;

        var availabilityEnd = bounds.AvailabilityEndUtc is { } end
            ? effective.NormalizeStored(end)
            : (DateTime?)null;

        return new GraphRecurrenceBounds(bounds.OccurrenceCount, lastStart, availabilityEnd);
    }
}
