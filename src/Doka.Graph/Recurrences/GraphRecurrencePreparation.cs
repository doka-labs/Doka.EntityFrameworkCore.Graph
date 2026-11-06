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

/// <summary>Retains canonical immutable rule values independently of execution bindings.</summary>
internal sealed class PreparedGraphRecurrence
{
    /// <summary>Creates a validated UTC descriptor after shared policy interpretation.</summary>
    internal PreparedGraphRecurrence(
        GraphTimeWindow firstWindow,
        long periodTicks,
        GraphRecurrenceBounds bounds
    )
    {
        FirstWindow = firstWindow;
        PeriodTicks = periodTicks;
        Bounds = bounds;
    }

    /// <summary>Gets the raw source's actual finite endpoints or actual infinities.</summary>
    internal GraphTimeWindow FirstWindow { get; }

    /// <summary>Gets the positive exact elapsed period.</summary>
    internal long PeriodTicks { get; }

    /// <summary>Gets normalized independent rule bounds.</summary>
    internal GraphRecurrenceBounds Bounds { get; }

    /// <summary>Opens a new bounded operation without capturing its source or execution in model metadata.</summary>
    internal GraphRecurrenceCursor Open(
        GraphTickRange coverage,
        GraphExecutionScope execution,
        IGraphRecurrenceExceptionSource? exceptions = null
    ) => new(this, coverage, execution, exceptions);
}
