namespace Doka.Graph;

/// <summary>Identifies finite coverage on the UTC tick axis, including its excluded M+1 boundary.</summary>
internal readonly record struct GraphTickRange
{
    /// <summary>Creates finite coverage; equality is an ordinary empty request.</summary>
    internal GraphTickRange(
        long startInclusive,
        long endExclusive
    )
    {
        if (startInclusive < 0
            || endExclusive < startInclusive
            || endExclusive > MaximumExclusive)
        {
            throw new ArgumentOutOfRangeException(nameof(endExclusive), "Invalid finite UTC coverage.");
        }

        StartInclusive = startInclusive;
        EndExclusive = endExclusive;
    }

    /// <summary>Gets the finite excluded boundary immediately after the largest representable DateTime tick.</summary>
    internal static long MaximumExclusive { get; } = DateTime.MaxValue.Ticks + 1;

    /// <summary>Gets the inclusive finite lower boundary.</summary>
    internal long StartInclusive { get; }

    /// <summary>Gets the excluded finite upper boundary; M+1 is not positive infinity.</summary>
    internal long EndExclusive { get; }

    /// <summary>Gets whether the request contains no representable tick.</summary>
    internal bool IsEmpty => StartInclusive == EndExclusive;

    /// <summary>Converts request bounds without stored precision or finite infinity sentinels.</summary>
    internal static GraphTickRange FromWindow(
        GraphTimeWindow window,
        GraphTimePolicy? policy = null
    )
    {
        var effective = policy ?? GraphTimePolicy.Ticks;
        var start = window.Start is { } first
            ? effective.ToUtc(first)
                .Ticks
            : 0;

        var end = window.End is { } last
            ? effective.ToUtc(last)
                .Ticks
            : MaximumExclusive;

        return new GraphTickRange(start, end);
    }

    /// <summary>Represents one query instant exactly, even at DateTime.MaxValue.</summary>
    internal static GraphTickRange Point(
        DateTime value,
        GraphTimePolicy? policy = null
    )
    {
        var ticks = (policy ?? GraphTimePolicy.Ticks).ToUtc(value)
            .Ticks;

        return new GraphTickRange(ticks, ticks + 1);
    }
}
