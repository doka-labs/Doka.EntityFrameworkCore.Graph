namespace Doka.Graph;

/// <summary>Maintains a qualified total order over the distinct nodes of one graph instance.</summary>
/// <typeparam name="TGraphKey">The complete graph-instance key type.</typeparam>
/// <typeparam name="TNodeKey">The complete node key type.</typeparam>
/// <typeparam name="TSortKey">The qualified scalar or composite sort key type.</typeparam>
/// <remarks>
/// This owner is not thread safe. Publish a clone to keep existing readers on a fixed version.
/// Comparers must be pure, mutually consistent and stable, and retained key objects must be immutable.
/// Keys may compare equal for different nodes; the qualified reference order resolves those ties.
/// </remarks>
[PublicAPI]
public sealed partial class GraphOrderedIndex<TGraphKey, TNodeKey, TSortKey>
    where TGraphKey : notnull
    where TNodeKey : notnull
{
    private readonly IEqualityComparer<TGraphKey> _graphEquality;
    private readonly IComparer<TSortKey> _keyComparer;
    private readonly SortedSet<Position> _ordered;
    private readonly PositionComparer _positions;
    private readonly IEqualityComparer<NodeReference<TGraphKey, TNodeKey>> _referenceEquality;
    private readonly IComparer<NodeReference<TGraphKey, TNodeKey>> _referenceOrder;
    private readonly Dictionary<NodeReference<TGraphKey, TNodeKey>, Position> _references;
    private long _version;

    /// <summary>Creates an empty index using already qualified ordering and equality rules.</summary>
    /// <param name="graph">The graph instance this index accepts.</param>
    /// <param name="keyComparer">The complete key order, including direction and null placement.</param>
    /// <param name="referenceOrder">The unique node order used to resolve equal sort keys.</param>
    /// <param name="referenceEquality">The mapping-qualified complete node equality.</param>
    /// <param name="graphEquality">The mapping-qualified graph-key equality.</param>
    public GraphOrderedIndex(
        GraphReference<TGraphKey> graph,
        IComparer<TSortKey> keyComparer,
        IComparer<NodeReference<TGraphKey, TNodeKey>> referenceOrder,
        IEqualityComparer<NodeReference<TGraphKey, TNodeKey>> referenceEquality,
        IEqualityComparer<TGraphKey> graphEquality
    )
    {
        graph.EnsureValid();
        ArgumentNullException.ThrowIfNull(keyComparer);
        ArgumentNullException.ThrowIfNull(referenceOrder);
        ArgumentNullException.ThrowIfNull(referenceEquality);
        ArgumentNullException.ThrowIfNull(graphEquality);
        Graph = graph;
        _keyComparer = keyComparer;
        _referenceOrder = referenceOrder;
        _referenceEquality = referenceEquality;
        _graphEquality = graphEquality;
        _positions = new PositionComparer(keyComparer, referenceOrder);
        _ordered = new SortedSet<Position>(_positions);
        _references = new Dictionary<NodeReference<TGraphKey, TNodeKey>, Position>(referenceEquality);
    }

    /// <summary>Gets the graph instance accepted by this index.</summary>
    public GraphReference<TGraphKey> Graph { get; }

    /// <summary>Gets the number of distinct indexed node identities.</summary>
    public int Count => _references.Count;

    /// <summary>Adds a node or replaces its captured key without copying the index.</summary>
    /// <param name="reference">The complete node identity within this graph.</param>
    /// <param name="sortKey">The captured qualified sort key.</param>
    /// <param name="cancellationToken">Cancels before the indivisible local update.</param>
    public void Set(
        NodeReference<TGraphKey, TNodeKey> reference,
        TSortKey sortKey,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        ValidateReference(reference);
        var next = new Position(new GraphOrderedEntry<TGraphKey, TNodeKey, TSortKey>(reference, sortKey), 0);
        var exists = _references.TryGetValue(reference, out var previous);

        if (exists)
        {
            _ordered.Remove(previous);
        }

        try
        {
            if (!_ordered.Add(next))
            {
                throw new InvalidOperationException("The qualified node order does not distinguish node identities.");
            }
        }
        catch
        {
            // WHY: A rejected replacement must preserve its prior entry and reference lookup.
            if (exists)
            {
                _ordered.Add(previous);
            }

            throw;
        }

        _references[reference] = next;
        _version++;
    }

    /// <summary>Removes one node identity without changing other nodes with the same sort key.</summary>
    /// <param name="reference">The complete node identity.</param>
    /// <param name="cancellationToken">Cancels before the indivisible local removal.</param>
    /// <returns>Whether the identity was present.</returns>
    public bool Remove(
        NodeReference<TGraphKey, TNodeKey> reference,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        ValidateReference(reference);

        if (!_references.TryGetValue(reference, out var position))
        {
            return false;
        }

        _ordered.Remove(position);
        _references.Remove(reference);
        _version++;

        return true;
    }

    /// <summary>Looks up a node by its complete identity.</summary>
    /// <param name="reference">The complete node identity.</param>
    /// <param name="entry">The captured entry only when the lookup succeeds.</param>
    /// <param name="cancellationToken">Cancels the lookup.</param>
    /// <returns>Whether the identity was present.</returns>
    public bool TryGet(
        NodeReference<TGraphKey, TNodeKey> reference,
        out GraphOrderedEntry<TGraphKey, TNodeKey, TSortKey> entry,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        ValidateReference(reference);
        var found = _references.TryGetValue(reference, out var position);
        entry = found
            ? position.Entry
            : default;

        return found;
    }

    /// <summary>Copies the current index for independent modification and fixed-reader publication.</summary>
    /// <param name="cancellationToken">Cancels copying before a new owner is returned.</param>
    /// <returns>An independently mutable owner with the same immutable key values and comparers.</returns>
    public GraphOrderedIndex<TGraphKey, TNodeKey, TSortKey> Clone(
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        var copy = new GraphOrderedIndex<TGraphKey, TNodeKey, TSortKey>(
            Graph,
            _keyComparer,
            _referenceOrder,
            _referenceEquality,
            _graphEquality);

        // WHY: Copying is an explicit publication operation; ordinary updates retain logarithmic tree work.
        foreach (var position in _ordered)
        {
            cancellationToken.ThrowIfCancellationRequested();
            copy._ordered.Add(position);
            copy._references.Add(position.Entry.Reference, position);
        }

        return copy;
    }

    private void ValidateReference(
        NodeReference<TGraphKey, TNodeKey> reference
    )
    {
        reference.EnsureValid();

        if (!reference.Graph.Equals(Graph, _graphEquality))
        {
            throw new ArgumentException("The node belongs to a different graph instance.", nameof(reference));
        }
    }

    private readonly struct Position
    {
        internal Position(
            GraphOrderedEntry<TGraphKey, TNodeKey, TSortKey> entry,
            sbyte fence
        )
        {
            Entry = entry;
            Fence = fence;
        }

        internal GraphOrderedEntry<TGraphKey, TNodeKey, TSortKey> Entry { get; }

        // WHY: Key fences seek around all duplicate keys without inventing a minimum/maximum node key.
        internal sbyte Fence { get; }
    }

    private sealed class PositionComparer : IComparer<Position>
    {
        private readonly IComparer<TSortKey> _keys;
        private readonly IComparer<NodeReference<TGraphKey, TNodeKey>> _nodes;

        internal PositionComparer(
            IComparer<TSortKey> keys,
            IComparer<NodeReference<TGraphKey, TNodeKey>> nodes
        )
        {
            _keys = keys;
            _nodes = nodes;
        }

        /// <summary>Gets or sets the active synchronous navigation scope, never retained across a yield.</summary>
        internal GraphExecutionScope? Scope { get; set; }

        public int Compare(
            Position x,
            Position y
        )
        {
            Scope?.AcquireTransition();

            if (x.Fence is -2
                || y.Fence is 2)
            {
                return x.Fence == y.Fence
                    ? 0
                    : -1;
            }

            if (x.Fence is 2
                || y.Fence is -2)
            {
                return x.Fence == y.Fence
                    ? 0
                    : 1;
            }

            var keyOrder = _keys.Compare(x.Entry.SortKey, y.Entry.SortKey);

            if (keyOrder is not 0)
            {
                return keyOrder;
            }

            return x.Fence != y.Fence
                ? x.Fence.CompareTo(y.Fence)
                : x.Fence is 0
                    ? _nodes.Compare(x.Entry.Reference, y.Entry.Reference)
                    : 0;
        }
    }
}
