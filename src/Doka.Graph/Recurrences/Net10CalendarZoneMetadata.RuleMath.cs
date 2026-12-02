namespace Doka.Graph;

internal static partial class Net10CalendarZoneMetadata
{
    /// <summary>Adds every boundary of UTC rule selection and the two source year selectors.</summary>
    internal static void AddSelectionCuts(
        CalendarZoneSnapshot snapshot,
        CalendarZonePartition.Builder cuts
    )
    {
        cuts.Add(TimeSpan.TicksPerDay);
        cuts.Add(new DateTime(9999, 12, 31).Ticks + 1);
        var rules = snapshot.Rules;

        // WHY: Raw inclusive endpoints and sub-millisecond base deltas are lost by public rule export.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < rules.Length; index++)
        {
            cuts.Checkpoint();
            var rule = rules[index];
            cuts.Add(
                rule.DateStart.Kind is DateTimeKind.Utc
                    ? rule.DateStart.Ticks
                    : CeilingDay(rule.DateStart.Ticks) - snapshot.BaseOffsetTicks);

            cuts.Add(
                rule.DateEnd.Kind is DateTimeKind.Utc
                    ? (Int128)rule.DateEnd.Ticks + 1
                    : FloorDay(rule.DateEnd.Ticks) + TimeSpan.TicksPerDay - snapshot.BaseOffsetTicks);
        }

        // WHY: CheckIsDst normalizes the UTC year, whereas GetDaylightTime uses the base-adjusted year.
        // Both affine selectors must remain constant in a slab; local year alone misses New Year cuts.
        var low = ClampToAxis((Int128)cuts.Start + Math.Min(0, snapshot.BaseOffsetTicks));
        var high = ClampToAxis((Int128)cuts.End - 1 + Math.Max(0, snapshot.BaseOffsetTicks));
        var firstYear = new DateTime(low).Year;
        var lastYear = new DateTime(high).Year;

        for (var year = firstYear; year <= lastYear; year++)
        {
            cuts.Checkpoint();
            var january = new DateTime(year, 1, 1).Ticks;
            cuts.Add(january);
            cuts.Add((Int128)january - snapshot.BaseOffsetTicks);
        }
    }

    /// <summary>Adds DST predicate boundaries within one fixed selector and year slab.</summary>
    internal static void AddDaylightCuts(
        CalendarZoneSnapshot snapshot,
        CalendarZonePartition.Builder cuts,
        long start,
        long end
    )
    {
        var utc = new DateTime(start, DateTimeKind.Utc);
        var index = SelectUtcRule(snapshot, utc, out var year);

        if (index < 0
            || !HasDaylight(snapshot.Rules[index]))
        {
            return;
        }

        var rule = snapshot.Rules[index];
        var daylight = DaylightBounds(snapshot, index, year);
        var previous = snapshot.Rules[index > 0
            ? index - 1
            : index];

        var startOffset = rule.NoDaylightTransitions
            ? Offset(snapshot, previous)
            : (Int128)snapshot.BaseOffsetTicks + rule.BaseUtcOffsetDeltaTicks;

        var endOffset = Offset(snapshot, rule);
        var startTime = daylight.Start - startOffset;
        var endTime = daylight.End - endOffset;
        var ignoreYear = false;

        if (IsMarker(rule, start: true)
            && Year(daylight.Start) > 1)
        {
            (startTime, ignoreYear) = MarkerStart(snapshot, Year(daylight.Start) - 1, startOffset);
        }

        if (IsMarker(rule, start: false)
            && Year(daylight.End) < 9999)
        {
            var (substitute, substituted) = MarkerEnd(snapshot, Year(daylight.End) + 1, endOffset);
            endTime = substitute;

            // WHY: A successful previous-year helper must survive an unsuccessful end helper.
            ignoreYear |= substituted;
        }

        // WHY: The framework evaluates these DateTime expressions before CheckIsDst. A wide result
        // outside the axis denotes a native fault slab, not a cut to clamp or an inactive rule to reject.
        if (!InAxis(startTime)
            || !InAxis(endTime)
            || !InAxis(
                rule.DaylightDeltaTicks > 0
                    ? endTime - rule.DaylightDeltaTicks
                    : startTime)
            || !InAxis(
                rule.DaylightDeltaTicks > 0
                    ? endTime
                    : startTime - rule.DaylightDeltaTicks))
        {
            return;
        }

        var adjustedEnd = (long)endTime;
        var targetYear = Year(startTime);
        var sourceYear = utc.Year;

        if (!ignoreYear
            && !rule.NoDaylightTransitions)
        {
            adjustedEnd = new DateTime(adjustedEnd).AddYears(targetYear - Year(endTime))
                .Ticks;
        }

        if (ignoreYear
            || rule.NoDaylightTransitions
            || targetYear == sourceYear)
        {
            AddPredicates(
                cuts,
                startTime,
                adjustedEnd,
                0,
                rule.NoDaylightTransitions,
                start,
                end);

            return;
        }

        AddYearShifted(
            cuts,
            startTime,
            adjustedEnd,
            rule.NoDaylightTransitions,
            start,
            end,
            sourceYear,
            targetYear);
    }

    /// <summary>Adds the predicates of a rule whose year differs from the source year, split at leap days.</summary>
    private static void AddYearShifted(
        CalendarZonePartition.Builder cuts,
        Int128 startTime,
        long adjustedEnd,
        bool noDaylightTransitions,
        long start,
        long end,
        int sourceYear,
        int targetYear
    )
    {
        var sourceJanuary = new DateTime(sourceYear, 1, 1).Ticks;
        var targetJanuary = new DateTime(targetYear, 1, 1).Ticks;
        var ordinaryShift = (Int128)targetJanuary - sourceJanuary;
        var sourceLeap = DateTime.IsLeapYear(sourceYear);
        var targetLeap = DateTime.IsLeapYear(targetYear);

        if (sourceLeap == targetLeap)
        {
            AddPredicates(
                cuts,
                startTime,
                adjustedEnd,
                ordinaryShift,
                noDaylightTransitions,
                start,
                end);

            return;
        }

        var march = new DateTime(sourceYear, 3, 1).Ticks;
        var leapStart = sourceLeap
            ? march - TimeSpan.TicksPerDay
            : march;

        cuts.Add(leapStart);
        cuts.Add(march);
        AddPredicates(
            cuts,
            startTime,
            adjustedEnd,
            ordinaryShift,
            noDaylightTransitions,
            start,
            Math.Min(end, leapStart));

        if (sourceLeap)
        {
            // WHY: AddYears maps both Feb 28 and Feb 29 to Feb 28 in a common target year.
            AddPredicates(
                cuts,
                startTime,
                adjustedEnd,
                ordinaryShift - TimeSpan.TicksPerDay,
                noDaylightTransitions,
                Math.Max(start, leapStart),
                Math.Min(end, march));
        }

        AddPredicates(
            cuts,
            startTime,
            adjustedEnd,
            ordinaryShift
            + (targetLeap
                ? TimeSpan.TicksPerDay
                : -TimeSpan.TicksPerDay),
            noDaylightTransitions,
            Math.Max(start, march),
            end);
    }

    /// <summary>Replaces a January-first start marker by the previous year's open daylight start.</summary>
    private static (Int128 Time, bool IgnoreYear) MarkerStart(
        CalendarZoneSnapshot snapshot,
        int previousYear,
        Int128 startOffset
    )
    {
        var previousIndex = SelectLocalRule(snapshot, new DateTime(previousYear, 12, 31).Ticks);

        if (previousIndex >= 0)
        {
            var previousBounds = DaylightBounds(snapshot, previousIndex, previousYear);
            var previousRule = snapshot.Rules[previousIndex];

            if (IsMarker(previousRule, start: false)
                || previousBounds.Start > previousBounds.End)
            {
                return (previousBounds.Start
                    - snapshot.BaseOffsetTicks
                    - previousRule.BaseUtcOffsetDeltaTicks, true);
            }
        }

        return (new DateTime(previousYear + 1, 1, 1).Ticks - startOffset, false);
    }

    /// <summary>Replaces a December-end marker by the next year's continuing daylight end.</summary>
    private static (Int128 Time, bool Substituted) MarkerEnd(
        CalendarZoneSnapshot snapshot,
        int nextYear,
        Int128 endOffset
    )
    {
        var nextIndex = SelectLocalRule(snapshot, new DateTime(nextYear, 1, 1).Ticks);

        if (nextIndex >= 0)
        {
            var nextRule = snapshot.Rules[nextIndex];

            if (IsMarker(nextRule, start: true)
                && IsMarker(nextRule, start: false))
            {
                return (new DateTime(nextYear, 12, 31).Ticks - Offset(snapshot, nextRule), true);
            }

            var nextBounds = DaylightBounds(snapshot, nextIndex, nextYear);

            if (IsMarker(nextRule, start: true)
                || (nextBounds.End < nextBounds.Start && !IsMarker(nextRule, start: false)))
            {
                return (nextBounds.End - Offset(snapshot, nextRule), true);
            }
        }

        return (new DateTime(nextYear, 1, 1).Ticks - 1 - endOffset, false);
    }
}
