using System.Runtime.InteropServices;

namespace Doka.Graph;

/// <summary>Owns immutable payload versions and parent aliases without interpreting search semantics.</summary>
/// <remarks>
/// Mutation is single-consumer. One synchronous reserve/construct/commit-or-cancel sequence may be pending;
/// deferred generators retain committed parent references instead of reserving future unmaterialized labels.
/// </remarks>
internal sealed class GraphSearchLabelArena<TPayload> : IDisposable
    where TPayload : struct
{
    private readonly List<Slot> _slots = [];
    private bool _disposed;
    private int _free = -1;
    private long _issuance;
    private long _pending;
    private int _pendingParent = -1;

    /// <summary>Creates empty storage; capacity does not invent retained semantic labels.</summary>
    internal GraphSearchLabelArena(
        GraphExecutionScope execution
    )
    {
        ArgumentNullException.ThrowIfNull(execution);
        Execution = execution;
    }

    /// <summary>Gets the one accounting authority used by this arena and its reference maps.</summary>
    internal GraphExecutionScope Execution { get; }

    /// <summary>Gets whether an independent reference or accounting cleanup failed.</summary>
    internal bool CleanupFailed { get; private set; }

    /// <summary>Gets the range of existing diagnostic indices, only for an explicitly observed live arena.</summary>
    internal int ObservedSlotCount => Execution.Observations is null || _disposed
        ? 0
        : _slots.Count;

    /// <summary>Ends the arena after external owners retire, clearing payloads and pending ownership.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        var failure = _pending == 0
            ? null
            : CancelPending(null);

        _disposed = true;

        for (var index = 0; index < _slots.Count; index++)
        {
            if (_slots[index].References > 0)
            {
                Execution.Observations?.RecordWork(GraphObservationMetric.AliasReleases, _slots[index].References);
                _slots[index] = default;
                Execution.Observations?.RecordWork(GraphObservationMetric.LabelRetirements);
                Execution.Observations?.RecordWork(GraphObservationMetric.ArenaPayloadClears);
                failure = ReleaseRecord(failure);
            }
        }

        _slots.Clear();
        _free = -1;
        Execution.Observations?.ChangeCapacity(GraphObservationStorage.ArenaSlots, _slots.Capacity, 0);
        GraphReadCleanup.Throw(failure);
    }

    /// <summary>Reserves the future payload and parent alias before complete payload construction.</summary>
    internal Reservation Reserve(
        int parent = -1
    )
    {
        EnsureLive();
        ArgumentOutOfRangeException.ThrowIfLessThan(parent, -1);

        if (_pending != 0)
        {
            // WHY: Committed generators own parent aliases; synchronous construction needs only one pending owner.
            throw new InvalidOperationException("A label construction reservation is already pending.");
        }

        var issuance = checked(_issuance + 1);
        Execution.Retain(1, GraphRetainedRole.LabelPayload);
        var referenced = false;

        try
        {
            if (parent >= 0)
            {
                AddReference(parent);
                referenced = true;
            }

            _issuance = issuance;
            _pendingParent = parent;
            _pending = issuance;

            return new Reservation(this, issuance);
        }
        catch (Exception primary)
        {
            Execution.Observations?.RecordWork(GraphObservationMetric.Compensations);
            var failure = ReleaseRecord(primary);

            if (referenced)
            {
                failure = CaptureRelease(parent, failure);
            }

            GraphReadCleanup.Throw(failure);

            throw;
        }
    }

    /// <summary>Publishes the reserved immutable payload with one initial caller-owned reference.</summary>
    internal int Commit(
        in Reservation reservation,
        in TPayload payload
    )
    {
        EnsurePending(in reservation);
        var observations = Execution.Observations;
        var oldCapacity = observations is null
            ? 0
            : _slots.Capacity;

        var slot = new Slot
        {
            Payload = payload,
            References = 1,
            ParentOrFree = _pendingParent,
        };

        int index;

        if (_free >= 0)
        {
            index = _free;
            var next = _slots[index].ParentOrFree;
            _slots[index] = slot;
            _free = next;
        }
        else
        {
            index = _slots.Count;
            _slots.Add(slot);
        }

        _pending = 0;
        _pendingParent = -1;
        observations?.RecordWork(GraphObservationMetric.LabelCommits);
        observations?.RecordWork(GraphObservationMetric.AliasAcquisitions);

        if (observations is not null)
        {
            var capacity = _slots.Capacity;
            observations.ChangeCapacity(GraphObservationStorage.ArenaSlots, oldCapacity, capacity);

            if (capacity > oldCapacity)
            {
                observations.RecordWork(GraphObservationMetric.ModeledArenaGrowthCopies, index);
            }
        }

        return index;
    }

    /// <summary>Compensates a still-pending construction without replacing its original failure.</summary>
    internal Exception? Cancel(
        in Reservation reservation,
        Exception? primary
    )
    {
        EnsurePending(in reservation);

        return CancelPending(primary);
    }

    /// <summary>Borrows payload only while an owning alias survives, never across growth, disposal or await.</summary>
    internal ref readonly TPayload Borrow(
        int index
    ) => ref Live(index)
        .Payload;

    /// <summary>Gets the one retained predecessor index, or minus one for a root payload.</summary>
    internal int Parent(
        int index
    ) => Live(index)
        .ParentOrFree;

    /// <summary>Acquires a payload alias; the alias's separate map/ticket record is owned by its consumer.</summary>
    internal void AddReference(
        int index
    )
    {
        ref var slot = ref Live(index);
        slot.References = checked(slot.References + 1);
        Execution.Observations?.RecordWork(GraphObservationMetric.AliasAcquisitions);
    }

    /// <summary>Releases an alias and preserves both primary and independent retirement failures.</summary>
    internal Exception? CaptureRelease(
        int index,
        Exception? primary
    )
    {
        try
        {
            ReleaseReference(index);
        }
        catch (Exception cleanup)
        {
            CleanupFailed = true;

            return GraphReadCleanup.Combine(primary, cleanup);
        }

        return primary;
    }

    private Exception? CancelPending(
        Exception? primary
    )
    {
        var parent = _pendingParent;
        _pending = 0;
        _pendingParent = -1;
        Execution.Observations?.RecordWork(GraphObservationMetric.Compensations);

        var failure = ReleaseRecord(primary);

        return parent >= 0
            ? CaptureRelease(parent, failure)
            : failure;
    }

    private void ReleaseReference(
        int index
    )
    {
        Exception? failure = null;

        do
        {
            ref var slot = ref Live(index);
            slot.References--;
            Execution.Observations?.RecordWork(GraphObservationMetric.AliasReleases);

            if (slot.References > 0)
            {
                break;
            }

            var parent = slot.ParentOrFree;

            // WHY: Only a fully retired, payload-free slot may reinterpret its parent field as a free link.
            slot = new Slot { ParentOrFree = _free };
            _free = index;
            Execution.Observations?.RecordWork(GraphObservationMetric.LabelRetirements);
            Execution.Observations?.RecordWork(GraphObservationMetric.ArenaPayloadClears);
            failure = ReleaseRecord(failure);
            index = parent;
        } while (index >= 0);

        GraphReadCleanup.Throw(failure);
    }

    private Exception? ReleaseRecord(
        Exception? primary
    )
    {
        var failure = GraphReadCleanup.Release(Execution, 1, primary, GraphRetainedRole.LabelPayload);
        CleanupFailed |= !ReferenceEquals(primary, failure);

        return failure;
    }

    private ref Slot Live(
        int index
    )
    {
        EnsureLive();

        if ((uint)index >= (uint)_slots.Count
            || _slots[index].References <= 0)
        {
            throw new InvalidOperationException("The label version is no longer live.");
        }

        return ref CollectionsMarshal
            .AsSpan(_slots)[index];
    }

    private void EnsurePending(
        in Reservation reservation
    )
    {
        EnsureLive();

        if (!ReferenceEquals(reservation.Owner, this)
            || reservation.Issuance == 0
            || reservation.Issuance != _pending)
        {
            throw new InvalidOperationException(
                "The label construction reservation is not owned or is no longer pending.");
        }
    }

    private void EnsureLive() => ObjectDisposedException.ThrowIf(_disposed, this);

    /// <summary>Borrows scalar slot metadata synchronously, without payload ownership or an escaping view.</summary>
    internal bool TryObserveSlot(
        int index,
        out SlotObservation observation
    )
    {
        observation = default;

        if (Execution.Observations is null
            || _disposed
            || (uint)index >= (uint)_slots.Count)
        {
            return false;
        }

        Execution.Observations.RecordWork(GraphObservationMetric.ObservationArenaSlotsScanned);
        ref readonly var slot = ref CollectionsMarshal
            .AsSpan(_slots)[index];

        if (slot.References == 0)
        {
            return false;
        }

        observation = new SlotObservation(index, slot.ParentOrFree, slot.References);

        return true;
    }

    /// <summary>Scans actual storage at a boundary, without another label registry or payload copy.</summary>
    internal ArenaObservation Observe()
    {
        var observations = Execution.Observations;

        if (observations is null || _disposed)
        {
            return default;
        }

        var live = 0;
        var maximumDepth = 0;
        Int128 references = 0;
        long links = 0;
        var slots = CollectionsMarshal.AsSpan(_slots);

        for (var index = 0; index < _slots.Count; index++)
        {
            if (!TryObserveSlot(index, out var slot))
            {
                continue;
            }

            live++;
            references += slot.References;
            var parent = slot.Parent;
            var depth = 0;

            while (parent >= 0)
            {
                if ((uint)parent >= (uint)slots.Length
                    || depth >= slots.Length
                    || slots[parent].References == 0)
                {
                    observations.Invalidate(GraphObservationInvalidity.InvalidArena);

                    break;
                }

                depth++;
                links++;
                parent = slots[parent].ParentOrFree;
            }

            maximumDepth = Math.Max(maximumDepth, depth);
        }

        observations.RecordWork(GraphObservationMetric.ObservationParentLinksScanned, links);

        if (references > long.MaxValue)
        {
            observations.Invalidate(GraphObservationInvalidity.ArithmeticOverflow);
        }

        return new ArenaObservation(
            live,
            _pending == 0
                ? 0
                : 1,
            _slots.Count - live,
            _slots.Count,
            _slots.Capacity,
            references > long.MaxValue
                ? long.MaxValue
                : (long)references,
            maximumDepth);
    }

    /// <summary>Contains only borrowed index/reference facts, never a copied witness.</summary>
    internal readonly record struct SlotObservation(
        int Index,
        int Parent,
        long References
    );

    /// <summary>Labels a boundary subset; this is not another exact whole-operation peak.</summary>
    internal readonly record struct ArenaObservation(
        int LivePayloads,
        int PendingPayloads,
        int FreeSlots,
        int UsedSlots,
        int Capacity,
        long LiveReferences,
        int MaximumParentDepth
    );

    /// <summary>Names one single-use pending construction without enlarging every committed slot.</summary>
    internal readonly record struct Reservation(
        GraphSearchLabelArena<TPayload> Owner,
        long Issuance
    );

    private struct Slot
    {
        internal TPayload Payload;
        internal long References;
        internal int ParentOrFree;
    }
}
