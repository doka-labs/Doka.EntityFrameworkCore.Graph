namespace Doka.Graph;

/// <summary>Owns recurrence selection arithmetic and bounded half-open contribution decisions.</summary>
internal static class GraphRecurrenceContribution
{
    /// <summary>Validates the count before any later bound or exception could conceal malformed input.</summary>
    internal static void ValidateCount(
        long? count
    )
    {
        if (count is <= 0)
        {
            throw new GraphRecurrenceException(
                GraphRecurrenceFailureReason.InvalidOccurrenceCount,
                "A recurrence occurrence count must be positive.",
                nameof(count));
        }
    }

    /// <summary>Computes mathematical floor division for a positive divisor, including negative numerators.</summary>
    internal static Int128 FloorDivide(
        Int128 numerator,
        long denominator
    )
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(denominator);
        var quotient = numerator / denominator;

        // WHY: C# truncates toward zero. Half-open overlap and Count formulas require floor instead.
        return numerator < 0 && numerator % denominator != 0
            ? quotient - 1
            : quotient;
    }

    /// <summary>Gets the last UTC index admitted by Count and the original-start bound.</summary>
    internal static Int128? LastPeriodicIndex(
        PreparedGraphRecurrence rule
    )
    {
        Int128? last = rule.Bounds.OccurrenceCount is { } count
            ? count - 1
            : null;

        if (rule.FirstWindow.Start is { } first
            && rule.Bounds.LastWindowStartUtc is { } bound)
        {
            var byStart = FloorDivide((Int128)bound.Ticks - first.Ticks, rule.PeriodTicks);
            last = last is { } byCount && byCount < byStart
                ? byCount
                : byStart;
        }

        return last;
    }

    /// <summary>Finds exact relevant indices using true joint prototype bounds before clipping.</summary>
    internal static GraphPeriodicIndexRange PeriodicIndices(
        PreparedGraphRecurrence rule,
        Int128? jointStart,
        Int128? jointEnd,
        GraphTickRange demand
    )
    {
        var first = jointEnd is { } end
            ? Int128.Max(0, FloorDivide(demand.StartInclusive - end, rule.PeriodTicks) + 1)
            : 0;

        var last = LastPeriodicIndex(rule);

        if (jointStart is { } start)
        {
            var byDemand = FloorDivide((Int128)demand.EndExclusive - 1 - start, rule.PeriodTicks);
            last = last is { } bound
                ? Int128.Min(bound, byDemand)
                : byDemand;
        }

        return demand.IsEmpty
            ? new GraphPeriodicIndexRange(0, -1)
            : new GraphPeriodicIndexRange(first, last);
    }

    /// <summary>Orders true starts with negative infinity before any finite extended tick.</summary>
    internal static int CompareStarts(
        BigInteger? left,
        BigInteger? right
    ) => left switch
    {
        { } first => right switch
        {
            { } second => first.CompareTo(second),
            _ => 1,
        },
        _ => right switch
        {
            null => 0,
            _ => -1,
        },
    };

    /// <summary>Orders true ends with positive infinity after any finite extended tick.</summary>
    internal static int CompareEnds(
        BigInteger? left,
        BigInteger? right
    ) => left switch
    {
        { } first => right switch
        {
            { } second => first.CompareTo(second),
            _ => -1,
        },
        _ => right switch
        {
            null => 0,
            _ => 1,
        },
    };

    /// <summary>Intersects true domains without substituting operational demand endpoints.</summary>
    internal static GraphJourneyTemporalRange? Intersect(
        GraphJourneyTemporalRange left,
        GraphJourneyTemporalRange right
    )
    {
        var start = CompareStarts(left.StartInclusive, right.StartInclusive) >= 0
            ? left.StartInclusive
            : right.StartInclusive;

        var end = CompareEnds(left.EndExclusive, right.EndExclusive) <= 0
            ? left.EndExclusive
            : right.EndExclusive;

        return start is { } first && end is { } last && first >= last
            ? null
            : new GraphJourneyTemporalRange(start, end);
    }

    /// <summary>Finds a positive true prefix before a source-owned cut without narrowing either endpoint.</summary>
    internal static bool PrefixBeforeCut(
        BigInteger? start,
        BigInteger? end,
        BigInteger? cutStart,
        out BigInteger? prefixEnd
    )
    {
        prefixEnd = CompareEnds(end, cutStart) <= 0 && cutStart is not null
            ? end
            : cutStart;

        return prefixEnd is not null && (start is null || start < prefixEnd);
    }

    /// <summary>Clips operational coverage by the rule's exclusive availability end.</summary>
    internal static GraphTickRange EffectiveCoverage(
        GraphTickRange requested,
        GraphRecurrenceBounds bounds
    )
    {
        var end = bounds.AvailabilityEndUtc is { } limit
            ? Math.Min(requested.EndExclusive, limit.Ticks)
            : requested.EndExclusive;

        return new GraphTickRange(requested.StartInclusive, Math.Max(requested.StartInclusive, end));
    }

    /// <summary>Tests a resolved logical occurrence against the selected valid-occurrence prefix.</summary>
    internal static bool AcceptOccurrence(
        long validOccurrenceNumber,
        GraphRecurrenceBounds bounds
    )
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(validOccurrenceNumber);

        return bounds.OccurrenceCount is not { } count || validOccurrenceNumber <= count;
    }

    /// <summary>Applies the original-window start limit before subtraction changes fragment starts.</summary>
    internal static bool AcceptOriginalStart(
        Int128? originalStart,
        GraphRecurrenceBounds bounds
    ) => originalStart is null
        || bounds.LastWindowStartUtc is not { } limit
        || originalStart <= limit.Ticks;

    /// <summary>Finds a positive prefix before a cut without materializing a candidate.</summary>
    internal static bool PrefixBeforeCut(
        long start,
        long end,
        long cutStart,
        out long prefixEnd
    )
    {
        prefixEnd = Math.Min(end, cutStart);

        return start < prefixEnd;
    }
}
