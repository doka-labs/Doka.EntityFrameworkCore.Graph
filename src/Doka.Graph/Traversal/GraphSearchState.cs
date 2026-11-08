namespace Doka.Graph;

/// <summary>Owns only the visit, frontier and optional stable witness records required by this search.</summary>
internal sealed class GraphSearchState<TNodeKey, TEdgeKey> : IDisposable
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    private readonly GraphExecutionScope _execution;
    private readonly Queue<GraphFrontier<TNodeKey>> _frontier = new();
    private readonly HashSet<TNodeKey>? _visited;
    private readonly Dictionary<TNodeKey, int>? _witnessByNode;
    private readonly List<GraphWitness<TNodeKey, TEdgeKey>>? _witnesses;
    private bool _disposed;
    private bool _hasActiveExpansion;
    private long _ownedRecords;

    /// <summary>Allocates fixed collection headers; bool/set searches allocate no predecessor arena.</summary>
    internal GraphSearchState(
        GraphExecutionScope execution,
        IEqualityComparer<TNodeKey> comparer,
        bool retainWitnesses,
        bool trackDiscoveries
    )
    {
        _execution = execution;

        if (retainWitnesses)
        {
            _witnessByNode = new Dictionary<TNodeKey, int>(comparer);
            _witnesses = new List<GraphWitness<TNodeKey, TEdgeKey>>();
        }
        else if (trackDiscoveries)
        {
            _visited = new HashSet<TNodeKey>(comparer);
        }
    }

    /// <summary>Gets whether this search has the requested predecessor arena.</summary>
    internal bool HasWitnesses => _witnesses is not null;

    /// <summary>Clears every search-owned payload and releases outstanding ownership after any failure.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _visited?.Clear();
        _witnessByNode?.Clear();
        _witnesses?.Clear();
        _frontier.Clear();
        _hasActiveExpansion = false;
        var count = _ownedRecords;
        _ownedRecords = 0;
        _execution.Release(count);
    }

    /// <summary>Borrows one immutable witness record until state disposal.</summary>
    internal GraphWitness<TNodeKey, TEdgeKey> Witness(
        int index
    ) => _witnesses is { } witnesses
        ? witnesses[index]
        : throw new InvalidOperationException("This search did not request path witnesses.");

    /// <summary>Seeds a root visit, optional witness and frontier, reserving each independent record first.</summary>
    internal int Seed(
        TNodeKey key
    )
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_witnessByNode is { } byNode)
        {
            Reserve();
            byNode.Add(key, 0);
            Reserve();
            _witnesses!.Add(new GraphWitness<TNodeKey, TEdgeKey>(key, -1, default!, default, false));
        }
        else if (_visited is { } visited)
        {
            Reserve();
            visited.Add(key);
        }

        Reserve();
        _frontier.Enqueue(
            new GraphFrontier<TNodeKey>(
                key,
                HasWitnesses
                    ? 0
                    : -1));

        return HasWitnesses
            ? 0
            : -1;
    }

    /// <summary>Discovers one canonical neighbor once, without allocating full path prefixes.</summary>
    internal bool Discover(
        in GraphArc<TNodeKey, TEdgeKey> arc,
        int parentIndex,
        bool enqueue,
        out int witnessIndex
    )
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (_witnessByNode is { } byNode)
        {
            if (byNode.TryGetValue(arc.Neighbor, out witnessIndex))
            {
                return false;
            }

            witnessIndex = _witnesses!.Count;
            Reserve();
            byNode.Add(arc.Neighbor, witnessIndex);
            Reserve();
            _witnesses.Add(
                new GraphWitness<TNodeKey, TEdgeKey>(
                    arc.Neighbor,
                    parentIndex,
                    arc.EdgeKey,
                    arc.Kind,
                    arc.IsReversed));
        }
        else
        {
            witnessIndex = -1;

            var visited = _visited
                ?? throw new InvalidOperationException("This direct-edge search does not track node discovery.");

            if (visited.Contains(arc.Neighbor))
            {
                return false;
            }

            Reserve();
            visited.Add(arc.Neighbor);
        }

        if (enqueue)
        {
            Reserve();
            _frontier.Enqueue(new GraphFrontier<TNodeKey>(arc.Neighbor, witnessIndex));
        }

        return true;
    }

    /// <summary>Transfers a queued record to active expansion; its reservation remains live.</summary>
    internal bool BeginExpansion(
        out GraphFrontier<TNodeKey> current
    )
    {
        if (_hasActiveExpansion)
        {
            throw new InvalidOperationException("The previous frontier expansion still owns its record.");
        }

        if (!_frontier.TryDequeue(out current))
        {
            return false;
        }

        // WHY: Dequeue removes a container entry, not the expanded node still needed by the reader.
        _hasActiveExpansion = true;

        return true;
    }

    /// <summary>Releases the transferred frontier record after its reader and batch have finished.</summary>
    internal void EndExpansion()
    {
        if (_hasActiveExpansion)
        {
            _hasActiveExpansion = false;
            _ownedRecords--;
            _execution.Release(1);
        }
    }

    /// <summary>Borrows queued source identities only until their next frontier mutation.</summary>
    internal IEnumerable<TNodeKey> PendingNodes()
    {
        // WHY: Borrow the native queue only until its next mutation, preserving its version checks across yield.
        // ReSharper disable once ForeachCanBeConvertedToQueryUsingAnotherGetEnumerator
        foreach (var pending in _frontier)
        {
            yield return pending.NodeKey;
        }
    }

    /// <summary>Records ownership immediately after a successful reservation and before insertion.</summary>
    private void Reserve()
    {
        _execution.Retain(1);
        _ownedRecords++;
    }
}

/// <summary>Stores one queued or actively expanded node and its optional stable predecessor index.</summary>
internal readonly record struct GraphFrontier<TNodeKey>(
    TNodeKey NodeKey,
    int WitnessIndex
)
    where TNodeKey : notnull;

/// <summary>Stores a stable predecessor link and the original oriented edge used to discover its node.</summary>
internal readonly record struct GraphWitness<TNodeKey, TEdgeKey>(
    TNodeKey NodeKey,
    int ParentIndex,
    TEdgeKey EdgeKey,
    EdgeKind Kind,
    bool IsReversed
)
    where TNodeKey : notnull
    where TEdgeKey : notnull;

/// <summary>Borrows a discovery or edge row for the current MoveNext interval, without owning a second row.</summary>
internal readonly struct GraphSearchVisit<TNodeKey, TEdgeKey>
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    private readonly TNodeKey _seed;
    private readonly GraphEdgeBatch<TNodeKey, TEdgeKey>? _batch;
    private readonly int _row;

    /// <summary>Creates the seed event, aliasing the root's existing visited/frontier identity.</summary>
    internal GraphSearchVisit(
        TNodeKey seed,
        int witnessIndex
    )
    {
        _seed = seed;
        _batch = null;
        _row = -1;
        CurrentNode = seed;
        WitnessIndex = witnessIndex;
        IsDiscovered = true;
    }

    /// <summary>Creates a borrowed current-row event; consumers project owned results before advancing.</summary>
    internal GraphSearchVisit(
        TNodeKey currentNode,
        GraphEdgeBatch<TNodeKey, TEdgeKey> batch,
        int row,
        bool isDiscovered,
        int witnessIndex
    )
    {
        _seed = default!;
        _batch = batch;
        _row = row;
        CurrentNode = currentNode;
        IsDiscovered = isDiscovered;
        WitnessIndex = witnessIndex;
    }

    /// <summary>Gets whether this is the root event rather than an edge projection.</summary>
    internal bool IsSeed => _batch is null;

    /// <summary>Gets the borrowed root or canonical row neighbor.</summary>
    internal TNodeKey NodeKey => _batch is null
        ? _seed
        : _batch[_row].Neighbor;

    /// <summary>Gets the currently expanded node whose frontier ownership remains live.</summary>
    internal TNodeKey CurrentNode { get; }

    /// <summary>Gets whether this row first discovered the neighbor.</summary>
    internal bool IsDiscovered { get; }

    /// <summary>Gets the stable requested witness index, or -1 in bool/set searches.</summary>
    internal int WitnessIndex { get; }

    /// <summary>Borrows the original row while this event is current.</summary>
    internal ref readonly GraphArc<TNodeKey, TEdgeKey> Arc => ref (_batch
        ?? throw new InvalidOperationException("The root event has no edge."))[_row];
}
