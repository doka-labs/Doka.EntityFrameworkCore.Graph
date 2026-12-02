namespace Doka.Graph;

internal sealed partial class GraphJourneyStateStore<TNodeKey, TEdgeKey>
{
    /// <summary>Scans actual live owners synchronously at a published boundary, without a second registry.</summary>
    internal void ObserveOwnership(
        GraphJourneyOwnershipBoundary boundary
    )
    {
        if (_execution.Observations is null
            || _diagnostics is null
            || _disposed)
        {
            return;
        }

        var arena = _arena.Observe();
        var map = _current.Observe();
        var initial = 0;
        var noncurrent = 0;

        for (var index = 0; index < _arena.ObservedSlotCount; index++)
        {
            if (!_arena.TryObserveSlot(index, out _))
            {
                continue;
            }

            if (Borrow(index)
                .IsInitial)
            {
                initial++;
            }
            else if (!_current.ContainsObservedIndex(index))
            {
                noncurrent++;
            }
        }

        var subset = new GraphJourneyOwnershipSubset(
            boundary,
            arena.LivePayloads,
            map.Entries,
            initial,
            noncurrent,
            arena.PendingPayloads,
            arena.FreeSlots,
            arena.UsedSlots,
            arena.LiveReferences,
            arena.MaximumParentDepth);

        _diagnostics.LastOwnership = subset;

        if (subset.NoncurrentPayloads > _diagnostics.MaximumNoncurrentOwnership.NoncurrentPayloads)
        {
            _diagnostics.MaximumNoncurrentOwnership = subset;
        }
    }

    private Key MakeKey(
        TNodeKey node,
        long arrival,
        long first,
        long waiting
    ) => new(
        node,
        arrival,
        _request.Objective is GraphJourneyObjective.Fastest
            ? first
            : 0,
        _request.MaximumTotalWait is not null
            ? waiting
            : 0);

    /// <summary>Requests an already-needed earlier arrival when R2 may consume a continuous bridge proof.</summary>
    internal long ContinuityStart(
        TNodeKey node,
        long suggested
    )
    {
        if ((_reductions & GraphJourneyReduction.R2) != 0
            && _dominance.TryGetValue(node, out var entries))
        {
            // WHY: Inspect retained bucket labels in place while preserving per-label execution checkpoints.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < entries.Count; index++)
            {
                _execution.Checkpoint();
                suggested = Math.Min(
                    suggested,
                    Borrow(entries[index])
                        .Arrival);
            }
        }

        return suggested;
    }

    /// <summary>Retains only the native continuity proof; this value never represents true infinity.</summary>
    private static GraphTickRange OperationalCoverage(
        GraphJourneyTemporalRange window
    )
    {
        var first = BigInteger.Max(0, window.StartInclusive ?? BigInteger.Zero);
        var last = BigInteger.Min(
            GraphTickRange.MaximumExclusive,
            window.EndExclusive ?? GraphTickRange.MaximumExclusive);

        return first > last
            ? throw new InvalidOperationException("An admitted node window has no native continuity coverage.")

            // WHY: R2 compares native arrivals only. Extended true bounds remain in the temporal source,
            // and the next visit demand is reopened; a clipped K here never proves unbounded availability.
            : new GraphTickRange((long)first, (long)last);
    }

    private static bool Covers(
        GraphTickRange coverage,
        long arrival
    ) => arrival >= coverage.StartInclusive && arrival < coverage.EndExclusive;

    private readonly record struct Key(
        TNodeKey Node,
        long Arrival,
        long First,
        long Waiting
    );

    private sealed class KeyComparer : IEqualityComparer<Key>
    {
        private readonly IEqualityComparer<TNodeKey> _comparer;

        public KeyComparer(
            IEqualityComparer<TNodeKey> comparer
        )
        {
            _comparer = comparer;
        }

        /// <inheritdoc />
        public bool Equals(
            Key left,
            Key right
        ) => left.Arrival == right.Arrival
            && left.First == right.First
            && left.Waiting == right.Waiting
            && _comparer.Equals(left.Node, right.Node);

        /// <inheritdoc />
        public int GetHashCode(
            Key value
        ) => HashCode.Combine(_comparer.GetHashCode(value.Node), value.Arrival, value.First, value.Waiting);
    }
}
