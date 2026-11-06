namespace Doka.Graph;

/// <summary>Validates typed calendar data while snapshot capture stays an explicit optional activation.</summary>
internal static class CalendarRecurrencePreparation
{
    /// <summary>Prepares a rule using a reusable snapshot without activating dynamic serialization again.</summary>
    internal static PreparedCalendarRecurrence Prepare(
        GraphRecurrence.Calendar rule,
        CalendarZoneSnapshot zone,
        GraphTimePolicy? policy = null
    )
    {
        ArgumentNullException.ThrowIfNull(rule);
        ArgumentNullException.ThrowIfNull(zone);
        ArgumentNullException.ThrowIfNull(rule.Pattern);
        ArgumentNullException.ThrowIfNull(rule.Window);
        ArgumentNullException.ThrowIfNull(rule.ClockResolution);
        ArgumentException.ThrowIfNullOrEmpty(rule.TimeZoneId);

        // WHY: Native TimeZoneInfo identity compares IDs with OrdinalIgnoreCase. A reused canonical
        // snapshot accepts the same spelling variants without a fresh native lookup per preparation.
        if (!StringComparer.OrdinalIgnoreCase.Equals(rule.TimeZoneId, zone.Id))
        {
            throw Failure(
                GraphRecurrenceFailureReason.UnsupportedClockMap,
                "The supplied snapshot does not identify the declared calendar zone.",
                nameof(rule.TimeZoneId));
        }

        ValidatePattern(rule.Pattern);
        ValidateResolution(rule.ClockResolution);
        ValidateWindow(rule.Window, rule.ClockResolution);

        if (rule.GeneratedWindowPolicy is not (GraphGeneratedWindowPolicy.SkipOccurrence
            or GraphGeneratedWindowPolicy.Error))
        {
            throw Failure(
                GraphRecurrenceFailureReason.InvalidClockPolicy,
                "An explicit generated-window policy is required.",
                nameof(rule.GeneratedWindowPolicy));
        }

        var effective = policy ?? GraphTimePolicy.Ticks;
        var anchor = effective.NormalizeStored(rule.AnchorUtc);
        var bounds = GraphRecurrencePreparation.NormalizeBounds(rule.Bounds, effective);
        var localDate = zone.ToLocal(anchor)
            .Date;

        return new PreparedCalendarRecurrence(
            rule.Pattern,
            zone,
            localDate,
            rule.Window,
            rule.ClockResolution,
            rule.GeneratedWindowPolicy,
            bounds);
    }

    /// <summary>Explicitly activates framework capture for callers without an already prepared zone owner.</summary>
    [RequiresDynamicCode("Framework calendar capture requires runtime serialization metadata.")]
    [RequiresUnreferencedCode("Framework calendar capture requires preserved TimeZoneInfo serialization metadata.")]
    internal static PreparedCalendarRecurrence Prepare(
        GraphRecurrence.Calendar rule,
        GraphTimePolicy? policy = null
    )
    {
        ArgumentNullException.ThrowIfNull(rule);
        var zone = CalendarZonePreparation.Capture(rule.TimeZoneId);

        return Prepare(rule, zone, policy);
    }

    /// <summary>Rejects malformed pattern parameters independently of missing-day replacement.</summary>
    internal static void ValidatePattern(
        GraphCalendarPattern pattern
    )
    {
        var valid = pattern switch
        {
            GraphCalendarPattern.Daily daily => daily.IntervalDays > 0,
            GraphCalendarPattern.Weekly weekly => weekly.IntervalWeeks > 0
                && (int)weekly.Day is >= 0 and <= 6,
            GraphCalendarPattern.Monthly monthly => monthly.IntervalMonths > 0
                && monthly.Day is >= 1 and <= 31
                && IsMissingDay(monthly.MissingDay),
            GraphCalendarPattern.Yearly yearly => yearly.IntervalYears > 0
                && yearly.Month is >= 1 and <= 12
                && yearly.Day is >= 1 and <= 31
                && IsMissingDay(yearly.MissingDay),
            _ => false,
        };

        if (!valid)
        {
            throw Failure(
                GraphRecurrenceFailureReason.InvalidCalendarPattern,
                "The calendar pattern contains an invalid interval, date or policy.",
                nameof(pattern));
        }
    }

    /// <summary>Validates both required clock choices before any occurrence could be omitted.</summary>
    internal static void ValidateResolution(
        GraphClockResolution resolution
    ) => resolution.Validate();

    /// <summary>Validates the selected form without treating a reversed generated pair as bad configuration.</summary>
    private static void ValidateWindow(
        GraphCalendarWindow window,
        GraphClockResolution resolution
    )
    {
        switch (window)
        {
            case GraphCalendarWindow.StartWithDuration duration:
                ValidateClock(duration.Start);

                if (duration.Duration.Ticks <= 0)
                {
                    throw Failure(
                        GraphRecurrenceFailureReason.InvalidCalendarWindow,
                        "An elapsed availability duration must be positive.",
                        nameof(duration.Duration));
                }

                break;
            case GraphCalendarWindow.LocalBoundaries boundaries:
                ValidateClock(boundaries.Start);
                ValidateClock(boundaries.End);

                if (boundaries.EndDayOffset < 0)
                {
                    throw Failure(
                        GraphRecurrenceFailureReason.InvalidCalendarWindow,
                        "The declared local end-day offset cannot be negative.",
                        nameof(boundaries.EndDayOffset));
                }

                if (boundaries.Pairing is { } pairing
                    && pairing is not (GraphBoundaryPairing.Outer or GraphBoundaryPairing.Corresponding))
                {
                    throw Failure(
                        GraphRecurrenceFailureReason.InvalidClockPolicy,
                        "The declared boundary pairing is unknown.",
                        nameof(boundaries.Pairing));
                }

                if (resolution.Fold is GraphClockFold.Both
                    && boundaries.Pairing is null)
                {
                    throw Failure(
                        GraphRecurrenceFailureReason.InvalidClockPolicy,
                        "Both fold candidates require an explicit boundary pairing.",
                        nameof(boundaries.Pairing));
                }

                break;
            default:
                throw Failure(
                    GraphRecurrenceFailureReason.InvalidCalendarWindow,
                    "The calendar window form is not supported.",
                    nameof(window));
        }
    }

    /// <summary>Uses the same half-open local-day clock contract for every calendar window form.</summary>
    private static void ValidateClock(
        TimeSpan clock
    )
    {
        if (clock.Ticks < 0
            || clock.Ticks >= TimeSpan.TicksPerDay)
        {
            throw Failure(
                GraphRecurrenceFailureReason.InvalidCalendarWindow,
                "A local clock offset must be within one local day.",
                nameof(clock));
        }
    }

    /// <summary>Recognizes only an explicit supported missing-day strategy.</summary>
    private static bool IsMissingDay(
        GraphMissingDay policy
    )
        => policy is GraphMissingDay.Skip or GraphMissingDay.LastDay or GraphMissingDay.Error;

    /// <summary>Creates definition failures without wrapping native zone or precision errors.</summary>
    private static GraphRecurrenceException Failure(
        GraphRecurrenceFailureReason reason,
        string message,
        string parameter
    ) => new(reason, message, parameter);
}
