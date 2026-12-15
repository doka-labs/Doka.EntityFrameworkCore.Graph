namespace Doka.Graph;

internal sealed partial class GraphWeightedState<TNodeKey, TEdgeKey, TCost, TExact, TArithmetic>
{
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
        // WHY: Every ancestor already has a current label, even when that label superseded the ancestor.
        // A first visit cannot close a cycle and must not walk the entire prefix of a linear path.
        if (!_current.ContainsKey(neighbor))
        {
            return false;
        }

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
}
