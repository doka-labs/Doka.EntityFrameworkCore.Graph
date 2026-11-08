namespace Doka.Graph;

/// <summary>Owns exact future-equivalence lookup and optional dominance membership using the shared arena.</summary>
internal sealed class GraphJourneyStateStore<TNodeKey, TEdgeKey> : IDisposable
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    private readonly GraphSearchLabelArena<GraphJourneyWitness<TNodeKey, TEdgeKey>> _arena;
    private readonly GraphLabelReferenceMap<Key, GraphJourneyWitness<TNodeKey, TEdgeKey>> _current;
    private readonly GraphJourneyDiagnostics? _diagnostics;
    private readonly Dictionary<TNodeKey, List<int>> _dominance;
    private readonly GraphExecutionScope _execution;
    private readonly GraphJourneyReduction _reductions;
    private readonly GraphJourneyRequest _request;
    private readonly bool _translation;
    private bool _cleanupFailed;
    private bool _disposed;

    internal GraphJourneyStateStore(
        GraphExecutionScope execution,
        IEqualityComparer<TNodeKey> comparer,
        GraphJourneyRequest request,
        GraphJourneyReduction reductions,
        bool translation,
        GraphJourneyDiagnostics? diagnostics
    )
    {
        _execution = execution;
        _request = request;
        _reductions = reductions;
        _translation = translation;
        _diagnostics = diagnostics;
        _arena = new GraphSearchLabelArena<GraphJourneyWitness<TNodeKey, TEdgeKey>>(execution);
        _current = new GraphLabelReferenceMap<Key, GraphJourneyWitness<TNodeKey, TEdgeKey>>(
            _arena,
            new KeyComparer(comparer));

        _dominance = new Dictionary<TNodeKey, List<int>>(comparer);
    }

    /// <summary>Gets retirement failure independently of its exception type.</summary>
    internal bool CleanupFailed => _cleanupFailed || _arena.CleanupFailed || _current.CleanupFailed;

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Exception? failure = null;

        foreach (var entries in _dominance.Values)
        {
            // WHY: Retire every indexed dominance alias before clearing its bucket and releasing bucket ownership.
            // ReSharper disable once ForCanBeConvertedToForeach
            // ReSharper disable once LoopCanBeConvertedToQuery
            for (var index = 0; index < entries.Count; index++)
            {
                failure = _arena.CaptureRelease(entries[index], failure);
            }

            var count = entries.Count;
            entries.Clear();
            _execution.Observations?.ChangeCapacity(GraphObservationStorage.DominanceEntries, entries.Capacity, 0);
            failure = GraphReadCleanup.ReleaseMany(
                _execution,
                [
                    new GraphRetainedRelease(count, GraphRetainedRole.DominanceEntry),
                    new GraphRetainedRelease(1, GraphRetainedRole.DominanceBucket),
                ],
                failure);
        }

        _execution.Observations?.ChangeCapacity(
            GraphObservationStorage.DominanceBuckets,
            _dominance.EnsureCapacity(0),
            0);

        _dominance.Clear();
        failure = GraphReadCleanup.Capture(_current, failure);
        failure = GraphReadCleanup.Capture(_arena, failure);
        _cleanupFailed |= failure is not null;
        GraphReadCleanup.Throw(failure);
    }

    /// <summary>Borrows one live immutable payload synchronously, never across growth or asynchronous IO.</summary>
    internal ref readonly GraphJourneyWitness<TNodeKey, TEdgeKey> Borrow(
        int index
    ) => ref _arena.Borrow(index);

    /// <summary>Gets the stable predecessor retained by this live payload's shared arena owner.</summary>
    internal int Parent(
        int index
    ) => _arena.Parent(index);

    /// <summary>Acquires an alias without disguising a separate agenda or dominance record.</summary>
    internal void AddReference(
        int index
    ) => _arena.AddReference(index);

    /// <summary>Releases an actual alias while preserving its primary and cleanup exceptions.</summary>
    internal Exception? CaptureRelease(
        int index,
        Exception? primary
    ) => _arena.CaptureRelease(index, primary);

    internal void NoteCleanupFailure(
        bool failed
    ) => _cleanupFailed |= failed;

    /// <summary>Creates the distinct not-yet-departed condition without publishing an ordinary arrival key.</summary>
    internal int Initial(
        GraphJourneyNodeFacts<TNodeKey> node
    )
    {
        var reservation = _arena.Reserve();

        try
        {
            return _arena.Commit(
                in reservation,
                new GraphJourneyWitness<TNodeKey, TEdgeKey>(
                    node,
                    _request.ReferenceTimeUtc.Ticks,
                    _request.ReferenceTimeUtc.Ticks,
                    0,
                    0,
                    default!,
                    default,
                    false,
                    _request.ReferenceTimeUtc.Ticks,
                    true,
                    default));
        }
        catch (Exception primary)
        {
            GraphReadCleanup.Throw(_arena.Cancel(in reservation, primary));

            throw;
        }
    }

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

        if (_dominance.TryGetValue(node, out var existing))
        {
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
                    if (_diagnostics is not null)
                    {
                        _diagnostics.Discarded++;
                    }

                    return -1;
                }
            }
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
    )
        => new(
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
    )
        => arrival >= coverage.StartInclusive && arrival < coverage.EndExclusive;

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
