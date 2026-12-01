namespace Doka.Graph;

internal sealed partial class GraphDurationContributionCursor
{
    private void AddMasked(
        GraphJourneyTemporalRange domain,
        GraphDurationFunction function,
        BigInteger shift,
        GraphRecurrenceBounds bounds,
        CancellationToken cancellationToken
    )
    {
        if (bounds.AvailabilityEndUtc is { } hardEnd)
        {
            var clipped = GraphRecurrenceContribution.Intersect(
                domain,
                new GraphJourneyTemporalRange(null, hardEnd.Ticks));

            if (clipped is not { } positive)
            {
                return;
            }

            domain = positive;
        }

        if (!domain.Overlaps(_demand))
        {
            return;
        }

        var start = domain.StartInclusive;

        // WHY: Apply stored cuts in order while advancing one surviving start boundary.
        for (var index = 0; _cuts is not null && index < _cuts.Count; index++)
        {
            _execution.Checkpoint(cancellationToken);
            var cut = _cuts.GetCut(index);

            if (cut.EndExclusive is { } cutEnd
                && start is { } current
                && cutEnd <= current)
            {
                continue;
            }

            if (cut.StartInclusive is { } cutStart
                && domain.EndExclusive is { } end
                && cutStart >= end)
            {
                break;
            }

            if (GraphRecurrenceContribution.PrefixBeforeCut(
                start,
                domain.EndExclusive,
                cut.StartInclusive,
                out var prefixEnd))
            {
                Add(new GraphJourneyTemporalRange(start, prefixEnd), function, shift, cancellationToken);
            }

            if (cut.EndExclusive is null
                || GraphRecurrenceContribution.CompareEnds(cut.EndExclusive, domain.EndExclusive) >= 0)
            {
                return;
            }

            start = cut.EndExclusive;
        }

        Add(new GraphJourneyTemporalRange(start, domain.EndExclusive), function, shift, cancellationToken);
    }

    private void Add(
        GraphJourneyTemporalRange domain,
        GraphDurationFunction function,
        BigInteger shift,
        CancellationToken cancellationToken
    )
    {
        _execution.Checkpoint(cancellationToken);

        if (!domain.Overlaps(_demand))
        {
            return;
        }

        _execution.Retain(1, GraphRetainedRole.DurationWorkingRow);
        var observations = _execution.Observations;
        var capacity = observations is null
            ? 0
            : _rows.Capacity;

        try
        {
            _rows.Add(new GraphDurationContribution(domain, function, shift));
            observations?.RecordWork(GraphObservationMetric.DurationRowsCopied);
            ObserveRaw(domain, function, shift);
        }
        catch (Exception primary)
        {
            GraphReadCleanup.Throw(
                GraphReadCleanup.Release(
                    _execution,
                    1,
                    primary,
                    GraphRetainedRole.DurationWorkingRow));
        }
        finally
        {
            observations?.ChangeCapacity(GraphObservationStorage.DurationRows, capacity, _rows.Capacity);
        }
    }

    private static GraphJourneyTemporalRange FromWindow(
        GraphTimeWindow window
    ) => new(window.Start?.Ticks, window.End?.Ticks);

    private static GraphJourneyTemporalRange Shift(
        GraphJourneyTemporalRange domain,
        BigInteger offset
    ) => new(domain.StartInclusive + offset, domain.EndExclusive + offset);
}
