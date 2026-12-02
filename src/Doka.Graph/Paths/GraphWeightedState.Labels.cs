namespace Doka.Graph;

internal sealed partial class GraphWeightedState<TNodeKey, TEdgeKey, TCost, TExact, TArithmetic>
{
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
