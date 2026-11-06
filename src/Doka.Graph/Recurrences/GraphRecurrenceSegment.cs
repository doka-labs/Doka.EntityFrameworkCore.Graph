namespace Doka.Graph;

/// <summary>Transfers one selected source range with exact finite extended boundaries or genuine infinities.</summary>
/// <remarks>
/// An analytic segment may represent the union of many selected occurrences; it does not invent one
/// occurrence identity or count receipt. A cursor reserves this record before the source constructs it.
/// </remarks>
internal struct GraphRecurrenceSegment
{
    /// <summary>Creates an extended selected range; null has its original mathematical infinity meaning.</summary>
    internal GraphRecurrenceSegment(
        Int128? start,
        Int128? end
    )
    {
        if (start is { } first
            && end is { } last
            && first >= last)
        {
            throw new ArgumentException("A selected recurrence segment must be positive.");
        }

        Start = start;
        End = end;
    }

    /// <summary>Gets the inclusive finite boundary or negative infinity.</summary>
    internal Int128? Start { get; private set; }

    /// <summary>Gets the excluded finite boundary or positive infinity.</summary>
    internal Int128? End { get; private set; }

    /// <summary>Clips the already owned record in place, without constructing an overlapping candidate copy.</summary>
    internal bool ClipTo(
        GraphTickRange coverage
    )
    {
        Start = Start is { } first && first > coverage.StartInclusive
            ? first
            : coverage.StartInclusive;

        End = End is { } last && last < coverage.EndExclusive
            ? last
            : coverage.EndExclusive;

        return Start < End;
    }

    /// <summary>Advances the remaining finite segment after an emitted or excluded prefix.</summary>
    internal void AdvanceTo(
        long start
    ) => Start = start;

    /// <summary>Extends one already owned finite clipped union without creating another retained record.</summary>
    internal void ExtendEndTo(
        Int128 end
    ) => End = end;
}
