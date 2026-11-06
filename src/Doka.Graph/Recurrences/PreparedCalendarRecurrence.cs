namespace Doka.Graph;

/// <summary>Owns immutable calendar values while execution state and exception readers remain per operation.</summary>
internal sealed class PreparedCalendarRecurrence
{
    /// <summary>Creates a descriptor only after complete definition and policy validation.</summary>
    internal PreparedCalendarRecurrence(
        GraphCalendarPattern pattern,
        CalendarZoneSnapshot zone,
        DateTime anchorLocalDate,
        GraphCalendarWindow window,
        GraphClockResolution resolution,
        GraphGeneratedWindowPolicy generatedWindowPolicy,
        GraphRecurrenceBounds bounds
    )
    {
        Pattern = pattern;
        Zone = zone;
        AnchorLocalDate = anchorLocalDate;
        Window = window;
        Resolution = resolution;
        GeneratedWindowPolicy = generatedWindowPolicy;
        Bounds = bounds;
        LocalStartTicks = window switch
        {
            GraphCalendarWindow.LocalBoundaries boundaries => boundaries.Start.Ticks,
            GraphCalendarWindow.StartWithDuration duration => duration.Start.Ticks,
            _ => throw new InvalidOperationException("A prepared calendar window must be a declared form."),
        };
    }

    /// <summary>Gets the original validated pattern; replacement dates never mutate its phase.</summary>
    internal GraphCalendarPattern Pattern { get; }

    /// <summary>Gets the separately owned immutable zone snapshot.</summary>
    internal CalendarZoneSnapshot Zone { get; }

    /// <summary>Gets the anchor's local date without an implicit clock-time lower bound.</summary>
    internal DateTime AnchorLocalDate { get; }

    /// <summary>Gets the declared window form.</summary>
    internal GraphCalendarWindow Window { get; }

    /// <summary>Gets the explicit local clock policies.</summary>
    internal GraphClockResolution Resolution { get; }

    /// <summary>Gets the explicit response to unusable selected window partners.</summary>
    internal GraphGeneratedWindowPolicy GeneratedWindowPolicy { get; }

    /// <summary>Gets normalized UTC count and contribution bounds.</summary>
    internal GraphRecurrenceBounds Bounds { get; }

    /// <summary>Gets the start clock ticks used by safe source-order lower bounds.</summary>
    internal long LocalStartTicks { get; }

    /// <summary>Gets a conservative exclusive upper bound on needed boundaries, relative to a local date.</summary>
    internal Int128 MaximumBoundaryOffsetTicks
    {
        get
        {
            var end = Window switch
            {
                GraphCalendarWindow.LocalBoundaries boundaries =>
                    (Int128)boundaries.EndDayOffset * TimeSpan.TicksPerDay + boundaries.End.Ticks,
                GraphCalendarWindow.StartWithDuration duration =>
                    (Int128)duration.Start.Ticks + duration.Duration.Ticks,
                _ => throw new InvalidOperationException("A prepared calendar window must be supported."),
            };

            // WHY: End alone cannot exclude an empty/reversed window whose start is still needed.
            // Start+one tick retains that exact boundary for validation. A single forward gap shift
            // is at most W; subtracting the minimum coefficient bounds every selected UTC partner.
            return Int128.Max(end, (Int128)LocalStartTicks + 1)
                + ((Int128)Zone.MaximumOffsetTicks - Zone.MinimumOffsetTicks)
                - Zone.MinimumOffsetTicks;
        }
    }

    /// <summary>Creates fresh accounted calendar state and reuses the common contribution cursor.</summary>
    internal GraphRecurrenceCursor Open(
        GraphTickRange coverage,
        GraphExecutionScope execution,
        IGraphRecurrenceExceptionSource? exceptions = null
    )
    {
        var effective = GraphRecurrenceContribution.EffectiveCoverage(coverage, Bounds);
        var source = new CalendarRecurrenceRangeSource(this, effective, execution);

        return new GraphRecurrenceCursor(source, coverage, effective, execution, exceptions);
    }
}
