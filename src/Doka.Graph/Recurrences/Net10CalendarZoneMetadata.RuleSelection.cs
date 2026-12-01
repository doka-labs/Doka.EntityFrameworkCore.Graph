namespace Doka.Graph;

internal static partial class Net10CalendarZoneMetadata
{
    /// <summary>Reproduces raw-rule binary selection, preserving its UTC and local endpoint asymmetry.</summary>
    private static int SelectUtcRule(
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
