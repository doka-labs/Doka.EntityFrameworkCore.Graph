namespace Doka.Graph;

/// <summary>Preserves true extended finite bounds separately from genuine infinity.</summary>
internal readonly record struct GraphJourneyTemporalRange
{
    internal GraphJourneyTemporalRange(
        BigInteger? startInclusive,
        BigInteger? endExclusive
    )
    {
        if (startInclusive is { } start
            && endExclusive is { } end
            && start >= end)
        {
            throw new ArgumentException("A true temporal domain must be positive.");
        }

        StartInclusive = startInclusive;
        EndExclusive = endExclusive;
    }

    internal BigInteger? StartInclusive { get; }

    internal BigInteger? EndExclusive { get; }

    internal bool IsUnbounded => StartInclusive is null && EndExclusive is null;

    internal bool Contains(
        BigInteger ticks
    ) => (StartInclusive is not { } start || ticks >= start)
        && (EndExclusive is not { } end || ticks < end);

    internal bool Overlaps(
        GraphTickRange demand
    ) => !demand.IsEmpty
        && (StartInclusive is not { } start || start < demand.EndExclusive)
        && (EndExclusive is not { } end || end > demand.StartInclusive);
}
