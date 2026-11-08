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
            var previousYear = Year(daylight.Start) - 1;
            var previousIndex = SelectLocalRule(snapshot, new DateTime(previousYear, 12, 31).Ticks);

            if (previousIndex >= 0)
            {
                var previousBounds = DaylightBounds(snapshot, previousIndex, previousYear);
                var previousRule = snapshot.Rules[previousIndex];

                if (IsMarker(previousRule, start: false)
                    || previousBounds.Start > previousBounds.End)
                {
                    startTime = previousBounds.Start
                        - snapshot.BaseOffsetTicks
                        - previousRule.BaseUtcOffsetDeltaTicks;

                    ignoreYear = true;
                }
                else
                {
                    startTime = new DateTime(previousYear + 1, 1, 1).Ticks - startOffset;
                }
            }
            else
            {
                startTime = new DateTime(previousYear + 1, 1, 1).Ticks - startOffset;
            }
        }

        if (IsMarker(rule, start: false)
            && Year(daylight.End) < 9999)
        {
            var nextYear = Year(daylight.End) + 1;
            var nextIndex = SelectLocalRule(snapshot, new DateTime(nextYear, 1, 1).Ticks);
            var substituted = false;

            if (nextIndex >= 0)
            {
                var nextRule = snapshot.Rules[nextIndex];

                if (IsMarker(nextRule, start: true)
                    && IsMarker(nextRule, start: false))
                {
                    endTime = new DateTime(nextYear, 12, 31).Ticks - Offset(snapshot, nextRule);
                    substituted = true;
                }
                else
                {
                    var nextBounds = DaylightBounds(snapshot, nextIndex, nextYear);

                    if (IsMarker(nextRule, start: true)
                        || (nextBounds.End < nextBounds.Start && !IsMarker(nextRule, start: false)))
                    {
                        endTime = nextBounds.End - Offset(snapshot, nextRule);
                        substituted = true;
                    }
                }
            }

            if (substituted)
            {
                // WHY: A successful previous-year helper must survive an unsuccessful end helper.
                ignoreYear = true;
            }
            else
            {
                endTime = new DateTime(nextYear, 1, 1).Ticks - 1 - endOffset;
            }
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
                rule.NoDaylightTransitions,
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
            rule.NoDaylightTransitions,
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
                rule.NoDaylightTransitions,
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
            rule.NoDaylightTransitions,
            Math.Max(start, march),
            end);
    }

    /// <summary>Reproduces raw-rule binary selection, preserving its UTC and local endpoint asymmetry.</summary>
    internal static int SelectUtcRule(
        CalendarZoneSnapshot snapshot,
        DateTime utc,
        out int year
    )
    {
        if (utc.Ticks < TimeSpan.TicksPerDay)
        {
            year = 1;

            return SelectLocalRule(snapshot, 0);
        }

        if (utc.Ticks > new DateTime(9999, 12, 31).Ticks)
        {
            year = 9999;

            return SelectLocalRule(snapshot, DateTime.MaxValue.Ticks);
        }

        var adjusted = (Int128)utc.Ticks + snapshot.BaseOffsetTicks;
        year = Year(adjusted);

        return SelectRule(snapshot, utc.Ticks, FloorDay(adjusted), isUtc: true);
    }

    private static int SelectLocalRule(
        CalendarZoneSnapshot snapshot,
        long local
    ) => SelectRule(snapshot, local, FloorDay(local), isUtc: false);

    private static int SelectRule(
        CalendarZoneSnapshot snapshot,
        long ticks,
        Int128 date,
        bool isUtc
    )
    {
        var rules = snapshot.Rules;
        var low = 0;
        var high = rules.Length - 1;

        while (low <= high)
        {
            var median = low + ((high - low) >> 1);
            var rule = rules[median];
            var previous = rules[median > 0
                ? median - 1
                : median];

            var startValue = isUtc
                ? ticks
                : ClampToAxis(ticks - Offset(snapshot, previous));

            var after = rule.DateStart.Kind is DateTimeKind.Utc
                ? startValue >= rule.DateStart.Ticks
                : date >= rule.DateStart.Ticks;

            if (!after)
            {
                high = median - 1;

                continue;
            }

            var endValue = isUtc
                ? ticks
                : ClampToAxis(ticks - Offset(snapshot, rule));

            var before = rule.DateEnd.Kind is DateTimeKind.Utc
                ? endValue <= rule.DateEnd.Ticks
                : date <= rule.DateEnd.Ticks;

            if (before)
            {
                return median;
            }

            low = median + 1;
        }

        return -1;
    }

    private static (Int128 Start, Int128 End) DaylightBounds(
        CalendarZoneSnapshot snapshot,
        int index,
        int year
    )
    {
        var rule = snapshot.Rules[index];

        if (rule.NoDaylightTransitions)
        {
            var previous = snapshot.Rules[index > 0
                ? index - 1
                : index];

            return (ClampToAxis(rule.DateStart.Ticks + Offset(snapshot, previous)),
                ClampToAxis(rule.DateEnd.Ticks + Offset(snapshot, rule)));
        }

        return (Transition(year, rule.DaylightTransitionStart), Transition(year, rule.DaylightTransitionEnd));
    }

    private static long Transition(
        int year,
        CalendarZoneTransition transition
    )
    {
        var days = DateTime.DaysInMonth(year, transition.Month);
        var day = Math.Min(days, transition.Day);

        if (!transition.IsFixedDateRule)
        {
            if (transition.Week <= 4)
            {
                var first = new DateTime(year, transition.Month, 1);
                day = 1
                    + ((int)transition.DayOfWeek - (int)first.DayOfWeek + 7) % 7
                    + 7 * (transition.Week - 1);
            }
            else
            {
                var last = new DateTime(year, transition.Month, days);
                day = days - ((int)last.DayOfWeek - (int)transition.DayOfWeek + 7) % 7;
            }
        }

        return new DateTime(year, transition.Month, day).Ticks + transition.TimeOfDayTicks;
    }

    private static void AddPredicates(
        CalendarZonePartition.Builder cuts,
        Int128 start,
        Int128 end,
        Int128 translation,
        bool inclusiveEnd,
        long pieceStart,
        long pieceEnd
    )
    {
        if (pieceStart >= pieceEnd)
        {
            return;
        }

        cuts.AddWithin(start - translation, pieceStart, pieceEnd);

        // WHY: Southern Hemisphere OR comparison is checked before the NoDaylightTransitions inclusive end.
        cuts.AddWithin(
            end
            - translation
            + (inclusiveEnd && start <= end
                ? 1
                : 0),
            pieceStart,
            pieceEnd);
    }

    private static bool HasDaylight(
        CalendarZoneRule rule
    ) => rule.DaylightDeltaTicks != 0
        || (rule.DaylightTransitionStart != default && rule.DaylightTransitionStart.TimeOfDayTicks != 0)
        || (rule.DaylightTransitionEnd != default
            && rule.DaylightTransitionEnd.TimeOfDayTicks != TimeSpan.TicksPerMillisecond);

    private static bool IsMarker(
        CalendarZoneRule rule,
        bool start
    )
    {
        var transition = start
            ? rule.DaylightTransitionStart
            : rule.DaylightTransitionEnd;

        return !rule.NoDaylightTransitions
            && transition.Month is 1
            && transition.Day is 1
            && transition.TimeOfDayTicks < TimeSpan.TicksPerSecond;
    }

    private static Int128 Offset(
        CalendarZoneSnapshot snapshot,
        CalendarZoneRule rule
    ) => (Int128)snapshot.BaseOffsetTicks + rule.BaseUtcOffsetDeltaTicks + rule.DaylightDeltaTicks;

    private static Int128 FloorDay(
        Int128 ticks
    ) => ticks / TimeSpan.TicksPerDay * TimeSpan.TicksPerDay;

    private static Int128 CeilingDay(
        Int128 ticks
    ) => (ticks + TimeSpan.TicksPerDay - 1) / TimeSpan.TicksPerDay * TimeSpan.TicksPerDay;

    private static int Year(
        Int128 ticks
    ) => new DateTime(checked((long)ticks)).Year;

    private static bool InAxis(
        Int128 ticks
    ) => ticks >= 0 && ticks < GraphTickRange.MaximumExclusive;

    private static long ClampToAxis(
        Int128 ticks
    ) => (long)Int128.Clamp(ticks, 0, GraphTickRange.MaximumExclusive - 1);
}
