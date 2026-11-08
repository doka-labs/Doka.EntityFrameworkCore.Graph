namespace Doka.Graph;

/// <summary>
/// Owns exact immutable label versions, their actual references and concrete current/frontier records.
/// </summary>
internal sealed class GraphWeightedState<TNodeKey, TEdgeKey, TCost, TExact, TArithmetic> : IDisposable
    where TNodeKey : notnull
    where TEdgeKey : notnull
    where TCost : struct
    where TExact : struct
    where TArithmetic : struct, IGraphCostArithmetic<TCost, TExact>
{
    private readonly GraphSearchLabelArena<Label> _arena;
    private readonly GraphExecutionScope _execution;
    private readonly PriorityQueue<int, Priority> _frontier = new(new PriorityComparer());
    private readonly GraphIndexedFrontier<TNodeKey, Priority>? _indexedFrontier;
    private int _active = -1;
    private bool _cleanupFailed;
    private GraphLabelReferenceMap<TNodeKey, Label> _current;
    private bool _disposed;
    private GraphLabelReferenceMap<TNodeKey, Label>? _next;

    /// <summary>Creates empty owners without inventing graph records or a mandatory cost-state copy.</summary>
    internal GraphWeightedState(
        GraphExecutionScope execution,
        IEqualityComparer<TNodeKey> comparer,
        bool indexedFrontier = false
    )
    {
        _execution = execution;
        _arena = new GraphSearchLabelArena<Label>(execution);
        _current = new GraphLabelReferenceMap<TNodeKey, Label>(_arena, comparer);

        if (indexedFrontier)
        {
            _indexedFrontier = new GraphIndexedFrontier<TNodeKey, Priority>(comparer, new PriorityComparer());
        }
    }

    /// <summary>
    /// Gets actual inline label storage independently of BigInteger backing arrays and arena headers.
    /// </summary>
    internal static int LabelPayloadBytes => Unsafe.SizeOf<Label>();

    /// <summary>Gets the actual inline priority storage used by this arithmetic specialization.</summary>
    internal static int PriorityBytes => Unsafe.SizeOf<Priority>();

    /// <summary>Gets completed-round current labels; the next round never mutates this input map.</summary>
    internal IReadOnlyDictionary<TNodeKey, int> Current => _current;

    /// <summary>Gets whether accounting or owner retirement failed independently of its exception type.</summary>
    internal bool CleanupFailed => _cleanupFailed
        || _arena.CleanupFailed
        || _current.CleanupFailed
        || (_next?.CleanupFailed ?? false);

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Exception? failure = null;

        try
        {
            EndExpansion();
        }
        catch (Exception cleanup)
        {
            failure = cleanup;
        }

        while (_frontier.TryDequeue(out var index, out _))
        {
            failure = GraphReadCleanup.Release(_execution, 1, failure);
            failure = _arena.CaptureRelease(index, failure);
        }

        if (_indexedFrontier is { } indexed)
        {
            while (indexed.TryRetire(out var index))
            {
                failure = GraphReadCleanup.Release(_execution, 3, failure);
                failure = _arena.CaptureRelease(index, failure);
            }
        }

        failure = ClearMap(_current, failure);

        if (_next is { } next)
        {
            _next = null;
            failure = ClearMap(next, failure);
        }

        failure = GraphReadCleanup.Capture(_arena, failure);

        if (_execution.Observations is { } observations)
        {
            observations.ChangeCapacity(
                GraphObservationStorage.WeightedFrontier,
                _indexedFrontier?.EntryCapacity ?? _frontier.EnsureCapacity(0),
                0);

            if (_indexedFrontier is { } observedIndexed)
            {
                observations.ChangeCapacity(
                    GraphObservationStorage.WeightedFrontierIndex,
                    observedIndexed.IndexCapacity,
                    0);
            }
        }

        _cleanupFailed |= failure is not null;
        GraphReadCleanup.Throw(failure);
    }

    /// <summary>Gets the immutable node scalar from a live borrowed label.</summary>
    internal TNodeKey Node(
        int index
    ) => Borrow(index)
        .Node!;

    /// <summary>Gets an immutable exact-cost scalar from a live label.</summary>
    internal TExact Cost(
        int index
    ) => Borrow(index)
        .Cost;

    /// <summary>Gets the label's hop count without copying the complete record.</summary>
    internal long Hops(
        int index
    ) => Borrow(index)
        .Hops;

    /// <summary>Gets the stable predecessor index, or minus one at the source.</summary>
    internal int Parent(
        int index
    ) => _arena.Parent(index);

    /// <summary>Gets the original edge identity of a non-source label.</summary>
    internal TEdgeKey Edge(
        int index
    ) => Borrow(index)
        .Edge!;

    /// <summary>Gets the original edge kind of non-source label.</summary>
    internal EdgeKind Kind(
        int index
    ) => Borrow(index)
        .Kind;

    /// <summary>Gets whether the stored traversal opposes the original endpoint order.</summary>
    internal bool IsReversed(
        int index
    ) => Borrow(index)
        .IsReversed;

    /// <summary>Seeds one exact source label, optionally adding the Dijkstra frontier entry.</summary>
    internal int Seed(
        TNodeKey source,
        bool enqueue
    )
    {
        var index = CreateLabel(
            source,
            TArithmetic.Zero,
            0,
            -1,
            default!,
            default,
            false);

        Exception? failure = null;

        try
        {
            _current.Put(source, index);

            if (enqueue)
            {
                Enqueue(index);
            }
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = _arena.CaptureRelease(index, failure);
        GraphReadCleanup.Throw(failure);

        return index;
    }

    /// <summary>Gets the current version only, without claiming that any search proof has completed.</summary>
    internal bool TryCurrent(
        TNodeKey node,
        out int index
    ) => _current.TryGetValue(node, out index);

    /// <summary>Transfers a queued entry to active expansion without prematurely releasing its record.</summary>
    internal bool BeginExpansion(
        out int index
    )
    {
        if (_active >= 0)
        {
            throw new InvalidOperationException("The previous weighted expansion still owns its frontier entry.");
        }

        if (_indexedFrontier is { } indexed)
        {
            if (!indexed.TryPop(out index))
            {
                return false;
            }

            _active = index;

            // WHY: The queue entry becomes the active alias; its dictionary entry and handle are retired.
            GraphReadCleanup.Throw(GraphReadCleanup.Release(_execution, 2, null));

            return true;
        }

        if (!_frontier.TryDequeue(out index, out _))
        {
            return false;
        }

        _active = index;

        return true;
    }

    /// <summary>Gets whether an immutable popped version is still the current version of its node.</summary>
    internal bool IsCurrent(
        int index
    ) => _current.TryGetValue(Node(index), out var current) && current == index;

    /// <summary>Enumerates future open anchors only when an explicit bounded prefetch consumer requests them.</summary>
    internal IEnumerable<TNodeKey> UpcomingNodes()
    {
        if (_indexedFrontier is { } indexed)
        {
            foreach (var node in indexed.Nodes)
            {
                yield return node;
            }

            yield break;
        }

        // WHY: Yield only current queued labels while retaining the native queue view's mutation checks.
        // ReSharper disable once ForeachCanBePartlyConvertedToQueryUsingAnotherGetEnumerator
        foreach (var queued in _frontier.UnorderedItems)
        {
            if (IsCurrent(queued.Element))
            {
                yield return Node(queued.Element);
            }
        }
    }

    /// <summary>Borrows the least live open priority after retiring stale immutable duplicate entries.</summary>
    internal bool TryPeekCurrent(
        out int index
    )
    {
        if (_active >= 0)
        {
            throw new InvalidOperationException("An active weighted expansion cannot inspect its frontier.");
        }

        if (_indexedFrontier is { } indexed)
        {
            return indexed.TryPeek(out index);
        }

        while (_frontier.TryPeek(out index, out _))
        {
            _execution.Checkpoint();

            if (IsCurrent(index))
            {
                return true;
            }

            BeginExpansion(out _);
            EndExpansion();
        }

        return false;
    }

    /// <summary>Retains a fixed meeting-point alias without copying its immutable witness chain.</summary>
    internal void HoldLabel(
        int index
    ) => _arena.AddReference(index);

    /// <summary>Releases a fixed meeting-point alias while preserving an earlier failure.</summary>
    internal Exception? ReleaseLabel(
        int index,
        Exception? failure
    ) => _arena.CaptureRelease(index, failure);

    /// <summary>Appends a proved suffix only after search termination; it does not enqueue new search work.</summary>
    internal int AppendWitness(
        int parent,
        TNodeKey neighbor,
        TEdgeKey edge,
        EdgeKind kind,
        bool reversed,
        TExact edgeCost
    )
    {
        var index = CreateLabel(
            neighbor,
            TArithmetic.Add(Cost(parent), edgeCost),
            checked(Hops(parent) + 1),
            parent,
            edge,
            kind,
            reversed);

        Exception? failure = null;

        try
        {
            _current.Put(neighbor, index);
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        GraphReadCleanup.Throw(_arena.CaptureRelease(index, failure));

        return index;
    }

    /// <summary>Retains a worklist label while replacing its current map entry can release that entry.</summary>
    internal void BeginWorklistExpansion(
        int index
    )
    {
        if (_active >= 0)
        {
            throw new InvalidOperationException("The previous weighted expansion still owns its label.");
        }

        _execution.Retain(1);

        try
        {
            _arena.AddReference(index);
            _active = index;
        }
        catch (Exception primary)
        {
            GraphReadCleanup.Throw(GraphReadCleanup.Release(_execution, 1, primary));

            throw;
        }
    }

    /// <summary>Proves a negative closed walk from immutable accumulated costs, never queue-count heuristics.</summary>
    internal bool ClosesNegativeCycle(
        int parent,
        TNodeKey neighbor,
        TExact cost
    )
    {
        var accumulated = TArithmetic.Add(Cost(parent), cost);

        for (var ancestor = parent; ancestor >= 0; ancestor = Parent(ancestor))
        {
            _execution.Checkpoint();

            if (_current.Comparer.Equals(Node(ancestor), neighbor)
                && TArithmetic.Compare(accumulated, Cost(ancestor)) < 0)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Releases the active frontier only after the complete expansion has finished using its label.</summary>
    internal void EndExpansion()
    {
        if (_active < 0)
        {
            return;
        }

        var index = _active;
        _active = -1;

        var failure = GraphReadCleanup.Release(_execution, 1, null);
        failure = _arena.CaptureRelease(index, failure);
        _cleanupFailed |= failure is not null;
        GraphReadCleanup.Throw(failure);
    }

    /// <summary>Starts a distinct output map, preserving the completed input map throughout the round.</summary>
    internal void BeginRound()
    {
        if (_next is not null)
        {
            throw new InvalidOperationException("A weighted round is already open.");
        }

        _next = new GraphLabelReferenceMap<TNodeKey, Label>(_arena, _current.Comparer);

        foreach (var entry in _current)
        {
            _execution.Checkpoint();
            _next.Put(entry.Key, entry.Value);
        }
    }

    /// <summary>Publishes a completely built round and retires the old map without changing label history.</summary>
    internal void CompleteRound()
    {
        var next = _next ?? throw new InvalidOperationException("No weighted round is open.");
        _next = null;

        var old = _current;
        _current = next;
        GraphReadCleanup.Throw(ClearMap(old, null));
    }

    /// <summary>Compares an exact cost and hop count against an immutable retained label.</summary>
    internal static int Compare(
        TExact cost,
        long hops,
        TExact otherCost,
        long otherHops
    )
    {
        var order = TArithmetic.Compare(cost, otherCost);

        return order != 0
            ? order
            : hops.CompareTo(otherHops);
    }

    /// <summary>Retains only a genuine lexicographic improvement, preserving its immutable parent version.</summary>
    internal int Improve(
        int parent,
        in GraphCostArc<TNodeKey, TEdgeKey, TCost> projection,
        TExact edgeCost,
        bool enqueue,
        bool inPlace = false
    )
    {
        var map = enqueue || inPlace
            ? _current
            : _next ?? throw new InvalidOperationException("No weighted round is open.");

        var neighbor = projection.Structural.Neighbor;
        var cost = TArithmetic.Add(Cost(parent), edgeCost);
        var hops = checked(Hops(parent) + 1);

        if (map.TryGetValue(neighbor, out var old)
            && Compare(cost, hops, Cost(old), Hops(old)) >= 0)
        {
            return -1;
        }

        var index = CreateLabel(
            neighbor,
            cost,
            hops,
            parent,
            projection.Structural.EdgeKey,
            projection.Structural.Kind,
            projection.Structural.IsReversed);

        Exception? failure = null;

        try
        {
            map.Put(neighbor, index);

            if (enqueue)
            {
                Enqueue(index);
            }
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = _arena.CaptureRelease(index, failure);
        GraphReadCleanup.Throw(failure);

        return index;
    }

    /// <summary>
    /// Records a failed cursor/batch cleanup so it cannot become a successful exploratory budget stop.
    /// </summary>
    internal void NoteCleanupFailure(
        bool failed
    ) => _cleanupFailed |= failed;

    /// <summary>
    /// Creates an immutable label after reservation and references its parent without copying prefixes.
    /// </summary>
    private int CreateLabel(
        TNodeKey node,
        TExact cost,
        long hops,
        int parent,
        TEdgeKey edge,
        EdgeKind kind,
        bool isReversed
    )
    {
        var reservation = _arena.Reserve(parent);

        try
        {
            return _arena.Commit(in reservation, new Label(node, cost, hops, edge, kind, isReversed));
        }
        catch (Exception primary)
        {
            GraphReadCleanup.Throw(_arena.Cancel(in reservation, primary));

            throw;
        }
    }

    /// <summary>Reserves a distinct priority entry even when an older version is still queued.</summary>
    private void Enqueue(
        int index
    )
    {
        if (_indexedFrontier is { } indexed)
        {
            EnqueueIndexed(indexed, index);

            return;
        }

        _execution.Retain(1);
        var observations = _execution.Observations;
        var oldCapacity = observations is null
            ? 0
            : _frontier.EnsureCapacity(0);

        var referenced = false;

        try
        {
            _arena.AddReference(index);
            referenced = true;
            _frontier.Enqueue(index, new Priority(Cost(index), Hops(index)));
            observations?.RecordWork(GraphObservationMetric.WeightedFrontierInsertions);
        }
        catch (Exception primary)
        {
            var failure = GraphReadCleanup.Release(_execution, 1, primary);
            _cleanupFailed |= !ReferenceEquals(primary, failure);

            if (referenced)
            {
                failure = _arena.CaptureRelease(index, failure);
            }

            GraphReadCleanup.Throw(failure);

            throw;
        }
        finally
        {
            observations?.ChangeCapacity(
                GraphObservationStorage.WeightedFrontier,
                oldCapacity,
                _frontier.EnsureCapacity(0));
        }
    }

    /// <summary>Retains one queue entry, dictionary entry and mutable position handle per open node.</summary>
    private void EnqueueIndexed(
        GraphIndexedFrontier<TNodeKey, Priority> indexed,
        int index
    )
    {
        var node = Node(index);
        var records = indexed.Contains(node)
            ? 0
            : 3;

        _execution.Retain(records);
        var observations = _execution.Observations;
        var oldCapacity = observations is null
            ? 0
            : indexed.EntryCapacity;

        var oldIndexCapacity = observations is null
            ? 0
            : indexed.IndexCapacity;

        var referenced = false;
        int previous;

        try
        {
            _arena.AddReference(index);
            referenced = true;
            previous = indexed.Put(node, index, new Priority(Cost(index), Hops(index)));
        }
        catch (Exception primary)
        {
            var failure = GraphReadCleanup.Release(_execution, records, primary);
            _cleanupFailed |= !ReferenceEquals(primary, failure);

            if (referenced)
            {
                failure = _arena.CaptureRelease(index, failure);
            }

            GraphReadCleanup.Throw(failure);

            throw;
        }
        finally
        {
            observations?.ChangeCapacity(
                GraphObservationStorage.WeightedFrontier,
                oldCapacity,
                indexed.EntryCapacity);

            observations?.ChangeCapacity(
                GraphObservationStorage.WeightedFrontierIndex,
                oldIndexCapacity,
                indexed.IndexCapacity);
        }

        if (previous >= 0)
        {
            observations?.RecordWork(GraphObservationMetric.WeightedFrontierReplacements);
            GraphReadCleanup.Throw(_arena.CaptureRelease(previous, null));
        }
        else
        {
            observations?.RecordWork(GraphObservationMetric.WeightedFrontierInsertions);
        }
    }

    /// <summary>
    /// Retires label references while the map remains counted, then clears keys before releasing map records.
    /// </summary>
    private Exception? ClearMap(
        GraphLabelReferenceMap<TNodeKey, Label> map,
        Exception? failure
    )
    {
        // WHY: Clearing aliases is not the end of the map owner's backing-storage lifetime.
        // Completed rounds and final disposal retire the map itself, including diagnostic capacity.
        failure = GraphReadCleanup.Capture(map, failure);
        _cleanupFailed |= map.CleanupFailed;

        return failure;
    }

    /// <summary>Borrows live arena storage; callers do not retain this view across growth or asynchronous IO.</summary>
    private ref readonly Label Borrow(
        int index
    ) => ref _arena.Borrow(index);

    /// <summary>Stores weighted scalars once; parent and lifetime belong to the shared arena.</summary>
    private readonly record struct Label(
        TNodeKey Node,
        TExact Cost,
        long Hops,
        TEdgeKey Edge,
        EdgeKind Kind,
        bool IsReversed
    );

    /// <summary>Stores the exact priority of one independently counted queued version.</summary>
    private readonly record struct Priority(
        TExact Cost,
        long Hops
    );

    /// <summary>Applies the single exact-cost then hop ordering to the BCL priority frontier.</summary>
    private sealed class PriorityComparer : IComparer<Priority>
    {
        /// <inheritdoc />
        public int Compare(
            Priority left,
            Priority right
        ) => GraphWeightedState<TNodeKey, TEdgeKey, TCost, TExact, TArithmetic>.Compare(
            left.Cost,
            left.Hops,
            right.Cost,
            right.Hops);
    }
}
