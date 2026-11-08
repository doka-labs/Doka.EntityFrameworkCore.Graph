namespace Doka.Graph;

/// <summary>Selects Gregorian dates from the original phase without feeding replacements back into it.</summary>
internal sealed class CalendarPatternCursor
{
    private readonly long _firstWeeklyTicks;
    private readonly PreparedCalendarRecurrence _rule;

    /// <summary>Creates a scalar cursor; no calendar positions are expanded or retained eagerly.</summary>
    internal CalendarPatternCursor(
        PreparedCalendarRecurrence rule,
        long coverageStart
    )
    {
        _rule = rule;
        _firstWeeklyTicks = rule.AnchorLocalDate.Ticks;

        if (rule.Pattern is GraphCalendarPattern.Weekly weekly)
        {
            var delta = ((int)weekly.Day - (int)rule.AnchorLocalDate.DayOfWeek + 7) % 7;
            _firstWeeklyTicks += delta * TimeSpan.TicksPerDay;
        }

        if (rule.Bounds.OccurrenceCount is null)
        {
            SeekBefore(coverageStart);
        }
    }

    /// <summary>Gets the actual next pattern position, independently of valid Count receipts.</summary>
    internal long Position { get; private set; }

    /// <summary>Gets a lower date for the next position without evaluating a missing-day error.</summary>
    internal bool TryPeekLowerDate(
        out DateTime date
    )
        => TryGetDate(false, out date, out _);

    /// <summary>Consumes one original pattern position, separating omitted dates from axis exhaustion.</summary>
    internal bool TryReadDate(
        out DateTime? date
    )
    {
        if (!TryGetDate(true, out var selected, out var omitted))
        {
            date = null;

            return false;
        }

        Position++;
        date = omitted
            ? null
            : selected;

        return true;
    }

    /// <summary>Advances a position only after its caller proves every needed boundary wholly past coverage.</summary>
    internal void SkipProvedPastPosition() => Position++;

    /// <summary>Derives one position using wide arithmetic before constructing any representable date.</summary>
    private bool TryGetDate(
        bool applyMissingDay,
        out DateTime date,
        out bool omitted
    )
    {
        var anchor = _rule.AnchorLocalDate;
        omitted = false;

        switch (_rule.Pattern)
        {
            case GraphCalendarPattern.Daily daily:
                return TryDate(
                    anchor.Ticks
                    + (Int128)Position * daily.IntervalDays * TimeSpan.TicksPerDay,
                    out date);
            case GraphCalendarPattern.Weekly weekly:
                return TryDate(
                    _firstWeeklyTicks
                    + (Int128)Position * weekly.IntervalWeeks * 7 * TimeSpan.TicksPerDay,
                    out date);
            case GraphCalendarPattern.Monthly monthly:
                var monthIndex = (Int128)(anchor.Year - 1) * 12
                    + anchor.Month
                    - 1
                    + (Int128)Position * monthly.IntervalMonths;

                if (monthIndex >= 9999 * 12)
                {
                    date = default;

                    return false;
                }

                return SelectDay(
                    (int)(monthIndex / 12) + 1,
                    (int)(monthIndex % 12) + 1,
                    monthly.Day,
                    monthly.MissingDay,
                    applyMissingDay,
                    out date,
                    out omitted);
            case GraphCalendarPattern.Yearly yearly:
                var year = anchor.Year + (Int128)Position * yearly.IntervalYears;

                if (year > 9999)
                {
                    date = default;

                    return false;
                }

                return SelectDay(
                    (int)year,
                    yearly.Month,
                    yearly.Day,
                    yearly.MissingDay,
                    applyMissingDay,
                    out date,
                    out omitted);
            default:
                throw new InvalidOperationException("A prepared calendar pattern must be supported.");
        }
    }

    /// <summary>Replaces only this original month; inactive pre-anchor positions do not raise errors.</summary>
    private bool SelectDay(
        int year,
        int month,
        int requestedDay,
        GraphMissingDay missingDay,
        bool applyMissingDay,
        out DateTime date,
        out bool omitted
    )
    {
        var days = DateTime.DaysInMonth(year, month);
        date = new DateTime(
            year,
            month,
            Math.Min(requestedDay, days),
            0,
            0,
            0,
            DateTimeKind.Unspecified);

        omitted = date < _rule.AnchorLocalDate;

        if (!applyMissingDay
            || omitted
            || requestedDay <= days)
        {
            return true;
        }

        switch (missingDay)
        {
            case GraphMissingDay.Skip:
                omitted = true;

                return true;
            case GraphMissingDay.LastDay:
                return true;
            case GraphMissingDay.Error:
                throw new GraphRecurrenceException(
                    GraphRecurrenceFailureReason.MissingCalendarDay,
                    "The needed original calendar position has no requested target day.",
                    nameof(requestedDay));
            case GraphMissingDay.Unspecified:
            default:
                // WHY: Preparation validated the missing-day policy before this cursor was created.
                throw new InvalidOperationException("A prepared missing-day policy must be explicit.");
        }
    }

    /// <summary>Skips only a prefix whose latest possible end cannot reach the requested UTC coverage.</summary>
    private void SeekBefore(
        long coverageStart
    )
    {
        var rule = _rule;
        var displacement = rule.Pattern switch
        {
            GraphCalendarPattern.Monthly => 30L * TimeSpan.TicksPerDay,
            GraphCalendarPattern.Yearly => 365L * TimeSpan.TicksPerDay,
            _ => 0,
        };

        // WHY: Period-start displacement belongs to the pattern. The prepared rule owns the
        // common window/clock envelope, including the start needed to validate nonpositive pairs.
        var latestBoundary = displacement + rule.MaximumBoundaryOffsetTicks;
        var lower = coverageStart - latestBoundary;
        var firstPeriodStart = rule.Pattern switch
        {
            GraphCalendarPattern.Monthly =>
                new DateTime(rule.AnchorLocalDate.Year, rule.AnchorLocalDate.Month, 1).Ticks,
            GraphCalendarPattern.Yearly => new DateTime(rule.AnchorLocalDate.Year, 1, 1).Ticks,
            GraphCalendarPattern.Weekly => _firstWeeklyTicks,
            _ => rule.AnchorLocalDate.Ticks,
        };

        if (lower < firstPeriodStart)
        {
            return;
        }

        var tick = (long)Int128.Min(lower, DateTime.MaxValue.Ticks);
        var target = new DateTime(tick, DateTimeKind.Unspecified);
        var anchor = rule.AnchorLocalDate;
        var index = rule.Pattern switch
        {
            GraphCalendarPattern.Daily daily => GraphRecurrenceContribution.FloorDivide(
                GraphRecurrenceContribution.FloorDivide(lower - anchor.Ticks, TimeSpan.TicksPerDay),
                daily.IntervalDays),
            GraphCalendarPattern.Weekly weekly => GraphRecurrenceContribution.FloorDivide(
                GraphRecurrenceContribution.FloorDivide(lower - _firstWeeklyTicks, TimeSpan.TicksPerDay),
                (long)weekly.IntervalWeeks * 7),
            GraphCalendarPattern.Monthly monthly => GraphRecurrenceContribution.FloorDivide(
                (target.Year - anchor.Year) * 12 + target.Month - anchor.Month,
                monthly.IntervalMonths),
            GraphCalendarPattern.Yearly yearly => GraphRecurrenceContribution.FloorDivide(
                target.Year - anchor.Year,
                yearly.IntervalYears),
            _ => 0,
        };

        // WHY: A period at or before lower has no needed boundary at or after coverageStart.
        // The first strictly later period preserves positive overlap and selected-window validation
        // without resolving irrelevant past positions whose UTC inverses may lie outside the axis.
        Position = (long)Int128.Max(0, index + 1);
    }

    /// <summary>Stops at the finite local DateTime axis without executing an overflowing date operation.</summary>
    private static bool TryDate(
        Int128 ticks,
        out DateTime date
    )
    {
        if (ticks < 0
            || ticks > DateTime.MaxValue.Ticks)
        {
            date = default;

            return false;
        }

        date = new DateTime((long)ticks, DateTimeKind.Unspecified);

        return true;
    }
}
