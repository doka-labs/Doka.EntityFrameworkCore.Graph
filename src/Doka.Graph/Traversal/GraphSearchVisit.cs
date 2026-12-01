namespace Doka.Graph;

/// <summary>Borrows a discovery or edge row for the current MoveNext interval, without owning a second row.</summary>
internal readonly struct GraphSearchVisit<TNodeKey, TEdgeKey>
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    private readonly GraphEdgeBatch<TNodeKey, TEdgeKey>? _batch;
    private readonly int _row;

    /// <summary>Creates the seed event, aliasing the root's existing visited/frontier identity.</summary>
    internal GraphSearchVisit(
        TNodeKey seed,
        int witnessIndex
    )
    {
        NodeKey = seed;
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
        NodeKey = default!;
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
        ? field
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
