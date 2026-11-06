namespace Doka.Graph;

/// <summary>Owns a binary heap with one entry and one position handle per open canonical node.</summary>
/// <remarks>Labels remain immutable arena versions; replacing a heap entry never edits a witness.</remarks>
internal sealed class GraphIndexedFrontier<TNodeKey, TPriority>
    where TNodeKey : notnull
{
    private readonly IComparer<TPriority> _comparer;
    private readonly List<Entry> _heap = [];
    private readonly Dictionary<TNodeKey, Handle> _positions;

    /// <summary>Creates empty storage in the source's qualified identity and priority domains.</summary>
    internal GraphIndexedFrontier(
        IEqualityComparer<TNodeKey> nodes,
        IComparer<TPriority> priorities
    )
    {
        _positions = new Dictionary<TNodeKey, Handle>(nodes);
        _comparer = priorities;
    }

    /// <summary>Gets the number of actual open records, excluding retired immutable labels.</summary>
    internal int Count => _heap.Count;

    /// <summary>Borrows the bounded-prefetch anchors without copying the complete frontier.</summary>
    internal IEnumerable<TNodeKey> Nodes => _positions.Keys;

    /// <summary>Gets actual currently allocated heap slots without reserving additional storage.</summary>
    internal int EntryCapacity => _heap.Capacity;

    /// <summary>Gets actual currently allocated position slots without growing the native dictionary.</summary>
    internal int IndexCapacity => _positions.EnsureCapacity(0);

    /// <summary>Tests whether replacing this node will retain the existing queue and position records.</summary>
    internal bool Contains(
        TNodeKey node
    ) => _positions.ContainsKey(node);

    /// <summary>Borrows the minimum open label without transferring its queue alias.</summary>
    internal bool TryPeek(
        out int label
    )
    {
        label = _heap.Count == 0
            ? -1
            : _heap[0].Label;

        return label >= 0;
    }

    /// <summary>Inserts or decreases a priority, returning the replaced label for alias retirement.</summary>
    internal int Put(
        TNodeKey node,
        int label,
        TPriority priority
    )
    {
        if (_positions.TryGetValue(node, out var handle))
        {
            var position = handle.Position;

            return Replace(handle, position, label, priority);
        }

        var added = _heap.Count;
        var created = new Handle(node, added);
        _positions.Add(node, created);

        try
        {
            _heap.Add(new Entry(created, label, priority));
        }
        catch
        {
            _positions.Remove(node);

            throw;
        }

        Rise(added);

        return -1;
    }

    /// <summary>Moves a replacement without rehashing native keys or changing the immutable prior label.</summary>
    private int Replace(
        Handle handle,
        int position,
        int label,
        TPriority priority
    )
    {
        var old = _heap[position];

        if (_comparer.Compare(priority, old.Priority) > 0)
        {
            throw new InvalidOperationException("An indexed frontier update must not increase priority.");
        }

        _heap[position] = new Entry(handle, label, priority);
        Rise(position);

        return old.Label;
    }

    /// <summary>Transfers the smallest label and removes its node's position handle.</summary>
    internal bool TryPop(
        out int label
    )
    {
        if (_heap.Count == 0)
        {
            label = -1;

            return false;
        }

        var first = _heap[0];
        var last = _heap[^1];
        _positions.Remove(first.Handle.Node);
        _heap.RemoveAt(_heap.Count - 1);

        if (_heap.Count > 0)
        {
            _heap[0] = last;
            last.Handle.Position = 0;
            Sink(0);
        }

        label = first.Label;

        return true;
    }

    /// <summary>Restores the heap after a decrease while keeping every position handle current.</summary>
    private void Rise(
        int index
    )
    {
        while (index > 0)
        {
            var parent = (index - 1) / 2;

            if (_comparer.Compare(_heap[parent].Priority, _heap[index].Priority) <= 0)
            {
                break;
            }

            Swap(parent, index);
            index = parent;
        }
    }

    /// <summary>Restores the heap after removing its smallest record.</summary>
    private void Sink(
        int index
    )
    {
        while (index < _heap.Count / 2)
        {
            var child = checked(index * 2 + 1);

            if (child + 1 < _heap.Count
                && _comparer.Compare(_heap[child + 1].Priority, _heap[child].Priority) < 0)
            {
                child++;
            }

            if (_comparer.Compare(_heap[index].Priority, _heap[child].Priority) <= 0)
            {
                break;
            }

            Swap(index, child);
            index = child;
        }
    }

    /// <summary>Moves heap records and their canonical-node handles together.</summary>
    private void Swap(
        int left,
        int right
    )
    {
        (_heap[left], _heap[right]) = (_heap[right], _heap[left]);
        _heap[left].Handle.Position = left;
        _heap[right].Handle.Position = right;
    }

    /// <summary>Retires aliases without hashing keys, even after a qualified comparer threw.</summary>
    internal bool TryRetire(
        out int label
    )
    {
        _positions.Clear();

        if (_heap.Count == 0)
        {
            label = -1;

            return false;
        }

        label = _heap[^1].Label;
        _heap.RemoveAt(_heap.Count - 1);

        return true;
    }

    /// <summary>Stores one queue alias separately from its position-map record.</summary>
    private readonly record struct Entry(
        Handle Handle,
        int Label,
        TPriority Priority
    );

    /// <summary>Stores one mutable location so heap swaps never invoke a Host key comparer.</summary>
    private sealed class Handle
    {
        public Handle(
            TNodeKey node,
            int position
        )
        {
            Node = node;
            Position = position;
        }

        internal TNodeKey Node { get; }
        internal int Position { get; set; }
    }
}
