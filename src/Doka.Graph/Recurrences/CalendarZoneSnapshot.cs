namespace Doka.Graph;

/// <summary>Retains the raw transition parameters without rebuilding a framework transition.</summary>
internal readonly record struct CalendarZoneTransition(
    long TimeOfDayTicks,
    int Month,
    int Week,
    int Day,
    DayOfWeek DayOfWeek,
    bool IsFixedDateRule
);

/// <summary>Preserves exact raw rule boundaries, including their UTC or unspecified kind.</summary>
internal readonly record struct CalendarZoneRule(
    DateTime DateStart,
    DateTime DateEnd,
    long DaylightDeltaTicks,
    long BaseUtcOffsetDeltaTicks,
    bool NoDaylightTransitions,
    CalendarZoneTransition DaylightTransitionStart,
    CalendarZoneTransition DaylightTransitionEnd
);

/// <summary>Owns immutable zone metadata independently of any operation's clock-map working state.</summary>
internal sealed class CalendarZoneSnapshot
{
    private readonly long[] _offsets;
    private readonly CalendarZoneRule[] _rules;

    /// <summary>Transfers the capture writer's exclusively owned completed rule array.</summary>
    internal CalendarZoneSnapshot(
        TimeZoneInfo zone,
        long baseOffsetTicks,
        CalendarZoneRule[] ownedRules,
        CalendarZoneCapture? capture = null
    )
    {
        Zone = zone;
        BaseOffsetTicks = baseOffsetTicks;
        _rules = ownedRules;
        _offsets = CollectOffsets(baseOffsetTicks, ownedRules, capture);
        MinimumOffsetTicks = _offsets[0];
        MaximumOffsetTicks = _offsets[^1];
    }

    /// <summary>Gets the privately frozen framework zone that labels exact UTC cells.</summary>
    internal TimeZoneInfo Zone { get; }

    /// <summary>Gets the supplied zone's identifier without a host or query dependency.</summary>
    internal string Id => Zone.Id;

    /// <summary>Gets the native standard base-offset coefficient in ticks.</summary>
    internal long BaseOffsetTicks { get; }

    /// <summary>Gets the smallest possible raw offset coefficient.</summary>
    internal long MinimumOffsetTicks { get; }

    /// <summary>Gets the largest possible raw offset coefficient.</summary>
    internal long MaximumOffsetTicks { get; }

    /// <summary>Gets the raw chronologically ordered rules as a borrowed read-only view.</summary>
    internal ReadOnlySpan<CalendarZoneRule> Rules => _rules;

    /// <summary>Gets every distinct possible raw offset coefficient, in increasing order.</summary>
    internal ReadOnlySpan<long> Offsets => _offsets;

    /// <summary>Evaluates the actual UTC clock map without accepting framework conversion clamping.</summary>
    internal DateTime ToLocal(
        DateTime utc
    )
    {
        if (utc.Kind is not DateTimeKind.Utc)
        {
            throw new ArgumentException("The clock-map input must be UTC.", nameof(utc));
        }

        // WHY: ConvertTimeFromUtc clamps at DateTime limits, which would invent local inverse plateaus.
        var localTicks = (Int128)utc.Ticks
            + Zone.GetUtcOffset(utc)
                .Ticks;

        return localTicks < 0 || localTicks > DateTime.MaxValue.Ticks
            ? throw new GraphRecurrenceException(
                GraphRecurrenceFailureReason.ClockRange,
                "The actual UTC clock image is outside the representable local range.",
                nameof(utc))
            : new DateTime((long)localTicks, DateTimeKind.Unspecified);
    }

    private static long[] CollectOffsets(
        long basis,
        ReadOnlySpan<CalendarZoneRule> rules,
        CalendarZoneCapture? capture
    )
    {
        var count = checked(1 + rules.Length * 2);
        capture?.Retain(count);
        var offsets = new long[count];
        offsets[0] = basis;

        // WHY: The base-plus-delta coefficient can differ by one tick; minute bucketing loses real cells.
        for (var index = 0; index < rules.Length; index++)
        {
            capture?.Checkpoint();
            var standard = (Int128)basis + rules[index].BaseUtcOffsetDeltaTicks;
            var daylight = standard + rules[index].DaylightDeltaTicks;

            if (standard < long.MinValue
                || standard > long.MaxValue
                || daylight < long.MinValue
                || daylight > long.MaxValue)
            {
                throw new GraphRecurrenceException(
                    GraphRecurrenceFailureReason.UnsupportedZoneSchema,
                    "A raw zone offset coefficient cannot be represented in ticks.",
                    nameof(rules));
            }

            offsets[1 + index * 2] = (long)standard;
            offsets[2 + index * 2] = (long)daylight;
        }

        capture?.Checkpoint();
        Array.Sort(offsets);
        var distinct = 1;

        // WHY: Compare with the last distinct offset and compact only into slots already scanned.
        for (var index = 1; index < offsets.Length; index++)
        {
            capture?.Checkpoint();
            if (offsets[index] != offsets[distinct - 1])
            {
                offsets[distinct++] = offsets[index];
            }
        }

        if (distinct != offsets.Length)
        {
            // WHY: Compaction temporarily holds both arrays; the old upper bound retires only after replacement.
            capture?.Retain(distinct);
            Array.Resize(ref offsets, distinct);
            capture?.ReleaseRecords(count);
        }

        return offsets;
    }
}
