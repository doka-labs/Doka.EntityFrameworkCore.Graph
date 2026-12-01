namespace Doka.Graph;

internal sealed partial class GraphJourneyDepartureCursor<TNodeKey, TEdgeKey>
{
    private BigInteger? BoundaryThrough(
        bool throughout,
        GraphJourneyWindowEvidence available
    )
    {
        // WHY: A finite terminal upper bound can exclude wide arrivals, but never authorize occupancy
        // outside Known. A native proved gap needs no inference about the undisclosed global tail.
        return (throughout, available.Known.EndExclusive < EdgeProof, _edgeCoverage.HasCompleteGlobalTailProof) switch
        {
            (true, true, _) => available.Known.EndExclusive,
            (true, false, true) => available.Domain.EndExclusive,
            _ => null,
        };
    }

    private GraphJourneyBoundaryFamily BoundaryFamily(
        BigInteger? through
    ) => new(
        new GraphJourneyTickInterval(_position, _pieceLast),
        _function,
        through,
        !_comparer.Equals(_edge.Arc.Neighbor, _target));

    private GraphJourneyBoundaryFamily BoundaryFamily()
    {
        var throughout = (_edge.AvailabilityRule ?? _request.EdgeAvailabilityRule)
            is GraphEdgeAvailabilityRule.Throughout;

        return BoundaryFamily(BoundaryThrough(throughout, _edgeWindow));
    }

    private GraphJourneyPriority? FutureMinimum() => _pieceLast < _domain.Last
        ? LowerAt(_pieceLast + 1, _pieceLast + 1)
        : null;

    private void PublishBoundary(
        GraphJourneyBoundaryCandidate? minimum
    )
    {
        if (minimum is { } boundary)
        {
            _boundaries.Add(boundary.Priority, boundary.Duration);
        }
    }

    private GraphJourneyWindowEvidence? Covering(
        List<GraphJourneyTemporalRange> windows,
        long instant,
        GraphTickRange proof
    )
    {
        if (!Contains(proof, instant))
        {
            return null;
        }

        GraphJourneyTemporalRange? union = null;
        var changed = true;

        while (changed)
        {
            changed = false;

            // WHY: Revisit the retained rows until no overlap extends the connected availability component.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < windows.Count; index++)
            {
                Execution.Checkpoint();
                Execution.Observations?.RecordWork(GraphObservationMetric.AvailabilityWindowsScanned);
                var row = windows[index];

                if (union is not { } current)
                {
                    if (row.Contains(instant))
                    {
                        union = row;
                        changed = true;
                    }

                    continue;
                }

                if ((current.EndExclusive is { } end && row.StartInclusive is { } start && start > end)
                    || (row.EndExclusive is { } otherEnd
                        && current.StartInclusive is { } otherStart
                        && otherStart > otherEnd))
                {
                    continue;
                }

                BigInteger? lower = current.StartInclusive is { } a && row.StartInclusive is { } b
                    ? BigInteger.Min(a, b)
                    : null;

                BigInteger? upper = current.EndExclusive is { } c && row.EndExclusive is { } d
                    ? BigInteger.Max(c, d)
                    : null;

                var combined = new GraphJourneyTemporalRange(lower, upper);
                changed |= combined != current;
                union = combined;
            }
        }

        if (union is not { } domain)
        {
            return null;
        }

        var first = BigInteger.Max(proof.StartInclusive, domain.StartInclusive ?? proof.StartInclusive);
        var last = BigInteger.Min(proof.EndExclusive, domain.EndExclusive ?? proof.EndExclusive);

        return new GraphJourneyWindowEvidence(domain, new GraphTickRange((long)first, (long)last));
    }

    private static GraphJourneyWindowEvidence Unbounded() => new(
        default,
        new GraphTickRange(0, GraphTickRange.MaximumExclusive));

    private static bool Contains(
        GraphTickRange range,
        long instant
    ) => instant >= range.StartInclusive && instant < range.EndExclusive;

    private long NextStart(
        List<GraphJourneyTemporalRange> windows,
        long instant,
        long fallback
    )
    {
        // WHY: Compare all retained starts to find the next boundary without assuming source row order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < windows.Count; index++)
        {
            Execution.Checkpoint();
            Execution.Observations?.RecordWork(GraphObservationMetric.AvailabilityWindowsScanned);

            if (windows[index].StartInclusive is { } start
                && start > instant
                && start < fallback)
            {
                fallback = (long)start;
            }
        }

        return fallback;
    }

    private static long NextBoundary(
        long last,
        BigInteger? bound,
        long first
    ) => bound is { } finite && finite > first && finite - 1 < last
        ? (long)(finite - 1)
        : last;
}
