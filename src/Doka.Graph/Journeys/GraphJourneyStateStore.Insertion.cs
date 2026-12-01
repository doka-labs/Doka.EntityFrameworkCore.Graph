namespace Doka.Graph;

internal sealed partial class GraphJourneyStateStore<TNodeKey, TEdgeKey>
{
    /// <summary>Publishes an admitted prefix; its caller alias survives until agenda publication.</summary>
    internal int TryAdd(
        int parent,
        in GraphJourneyEdgeFacts<TNodeKey, TEdgeKey> edge,
        long departure,
        long arrival,
        long first,
        long waiting,
        long hops,
        GraphJourneyTemporalRange visitWindow,
        GraphTickRange? provedVisitCoverage = null
    )
    {
        var node = edge.Target.Inspection.CanonicalKey;
        var key = MakeKey(node, arrival, first, waiting);

        if (_diagnostics is not null)
        {
            _diagnostics.Generated++;
        }

        if (_current.TryGetValue(key, out var old)
            && Borrow(old)
                .Hops
            <= hops)
        {
            if (_diagnostics is not null)
            {
                _diagnostics.Discarded++;
            }

            return -1;
        }

        if (IsDominated(
            node,
            arrival,
            first,
            waiting,
            hops,
            visitWindow,
            provedVisitCoverage))
        {
            if (_diagnostics is not null)
            {
                _diagnostics.Discarded++;
            }

            return -1;
        }

        var reservation = _arena.Reserve(parent);
        int index;

        try
        {
            index = _arena.Commit(
                in reservation,
                new GraphJourneyWitness<TNodeKey, TEdgeKey>(
                    edge.Target,
                    arrival,
                    first,
                    waiting,
                    hops,
                    edge.Arc.EdgeKey,
                    edge.Arc.Kind,
                    edge.Arc.IsReversed,
                    departure,
                    false,
                    provedVisitCoverage ?? OperationalCoverage(visitWindow)));
        }
        catch (Exception primary)
        {
            GraphReadCleanup.Throw(_arena.Cancel(in reservation, primary));

            throw;
        }

        try
        {
            _current.Put(key, index);

            if ((_reductions & (GraphJourneyReduction.R1 | GraphJourneyReduction.R2 | GraphJourneyReduction.R4)) != 0)
            {
                PublishDominance(node, index);
            }

            if (_diagnostics is not null)
            {
                _diagnostics.Admitted++;
            }

            return index;
        }
        catch (Exception primary)
        {
            GraphReadCleanup.Throw(_arena.CaptureRelease(index, primary));

            throw;
        }
    }

    /// <summary>Reports whether a current retained label at the same node dominates the candidate.</summary>
    private bool IsDominated(
        TNodeKey node,
        long arrival,
        long first,
        long waiting,
        long hops,
        GraphJourneyTemporalRange visitWindow,
        GraphTickRange? provedVisitCoverage
    )
    {
        if (!_dominance.TryGetValue(node, out var existing))
        {
            return false;
        }

        // WHY: Keep the retained bucket scan indexed while checking each label's current dominance status.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var offset = 0; offset < existing.Count; offset++)
        {
            _execution.Checkpoint();
            ref readonly var other = ref Borrow(existing[offset]);

            if (!IsCurrent(existing[offset]))
            {
                continue;
            }

            _execution.Observations?.RecordWork(GraphObservationMetric.DominanceComparisons);

            if (GraphJourneyDominance.Dominates(
                in other,
                arrival,
                first,
                waiting,
                hops,
                _request,
                _reductions,
                _translation,
                Covers(other.VisitCoverage, arrival)
                || Covers(provedVisitCoverage ?? OperationalCoverage(visitWindow), other.Arrival)))
            {
                return true;
            }
        }

        return false;
    }

    internal bool IsCurrent(
        int index
    )
    {
        ref readonly var value = ref Borrow(index);

        return value.IsInitial
            || (_current.TryGetValue(
                    MakeKey(value.Node.Inspection.CanonicalKey, value.Arrival, value.FirstDeparture, value.TotalWait),
                    out var current)
                && current == index);
    }

    /// <summary>Retires dominated lookup ownership only after the new label's agenda owner exists.</summary>
    internal void Prune(
        int index
    )
    {
        ref readonly var winner = ref Borrow(index);
        var node = winner.Node.Inspection.CanonicalKey;

        if (!_dominance.TryGetValue(node, out var entries))
        {
            return;
        }

        // WHY: Descending indices keep removal of a dominated alias from skipping an unvisited entry.
        for (var offset = entries.Count - 1; offset >= 0; offset--)
        {
            _execution.Checkpoint();
            var old = entries[offset];

            if (old == index)
            {
                continue;
            }

            ref readonly var value = ref Borrow(old);

            if (IsCurrent(old))
            {
                _execution.Observations?.RecordWork(GraphObservationMetric.DominanceComparisons);

                if (!GraphJourneyDominance.Dominates(
                    in winner,
                    value.Arrival,
                    value.FirstDeparture,
                    value.TotalWait,
                    value.Hops,
                    _request,
                    _reductions,
                    _translation,
                    Covers(winner.VisitCoverage, value.Arrival) || Covers(value.VisitCoverage, winner.Arrival)))
                {
                    continue;
                }
            }

            var failure = _current.CaptureRemove(
                MakeKey(node, value.Arrival, value.FirstDeparture, value.TotalWait),
                old,
                null);

            GraphReadCleanup.Throw(failure);
            entries.RemoveAt(offset);
            failure = _arena.CaptureRelease(old, null);
            failure = GraphReadCleanup.Release(_execution, 1, failure, GraphRetainedRole.DominanceEntry);
            _cleanupFailed |= failure is not null;
            GraphReadCleanup.Throw(failure);
            if (_diagnostics is not null)
            {
                _diagnostics.Dominated++;
            }
        }
    }

    private void PublishDominance(
        TNodeKey node,
        int index
    )
    {
        if (!_dominance.TryGetValue(node, out var entries))
        {
            _execution.Retain(1, GraphRetainedRole.DominanceBucket);
            var capacity = _execution.Observations is null
                ? 0
                : _dominance.EnsureCapacity(0);

            try
            {
                entries = [];
                _dominance.Add(node, entries);
            }
            catch (Exception primary)
            {
                GraphReadCleanup.Throw(
                    GraphReadCleanup.Release(
                        _execution,
                        1,
                        primary,
                        GraphRetainedRole.DominanceBucket));

                throw;
            }
            finally
            {
                _execution.Observations?.ChangeCapacity(
                    GraphObservationStorage.DominanceBuckets,
                    capacity,
                    _dominance.EnsureCapacity(0));
            }
        }

        _execution.Retain(1, GraphRetainedRole.DominanceEntry);
        var referenced = false;
        var before = entries.Capacity;

        try
        {
            _arena.AddReference(index);
            referenced = true;
            entries.Add(index);
        }
        catch (Exception primary)
        {
            var failure = GraphReadCleanup.Release(_execution, 1, primary, GraphRetainedRole.DominanceEntry);

            if (referenced)
            {
                failure = _arena.CaptureRelease(index, failure);
            }

            GraphReadCleanup.Throw(failure);

            throw;
        }
        finally
        {
            _execution.Observations?.ChangeCapacity(GraphObservationStorage.DominanceEntries, before, entries.Capacity);
        }
    }
}
