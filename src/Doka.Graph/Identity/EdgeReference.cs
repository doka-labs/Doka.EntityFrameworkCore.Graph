namespace Doka.Graph;

/// <summary>Addresses one mapped edge and describes its complete endpoints without copying its payload.</summary>
/// <typeparam name="TGraphKey">The complete mapped graph-instance key type.</typeparam>
/// <typeparam name="TNodeKey">The complete mapped node-key type.</typeparam>
/// <typeparam name="TEdgeKey">A structural simple-edge key or independent mapped multi edge key.</typeparam>
/// <remarks>
/// Identity is graph plus edge key. Endpoints and kind describe the observed edge, so a later endpoint
/// replacement does not change a multi edge's independent identity. Ordinary equality uses CLR keys;
/// the binding's qualified comparer is required where native database equality differs. The graph
/// value retains its complete bound domain or relative local meaning without a context or connection.
/// Key values and their equality rules must remain stable while retained in a collection.
/// </remarks>
[PublicAPI]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public readonly struct
    EdgeReference<TGraphKey, TNodeKey, TEdgeKey> : IEquatable<EdgeReference<TGraphKey, TNodeKey, TEdgeKey>>
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    /// <summary>Creates an edge address and its observed structural description.</summary>
    /// <param name="graph">The graph instance in the bound definition and store.</param>
    /// <param name="key">The complete edge identity within that graph.</param>
    /// <param name="source">The observed complete source key.</param>
    /// <param name="target">The observed complete target key.</param>
    /// <param name="kind">The observed structural kind.</param>
    /// <exception cref="ArgumentNullException">An edge or endpoint key is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="kind" /> is unknown.</exception>
    /// <exception cref="InvalidOperationException"><paramref name="graph" /> has a missing key.</exception>
    public EdgeReference(
        GraphReference<TGraphKey> graph,
        TEdgeKey key,
        TNodeKey source,
        TNodeKey target,
        EdgeKind kind
    )
    {
        graph.EnsureValid();
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(target);

        EdgeKindRules.Validate(kind, nameof(kind));

        Graph = graph;
        Key = key;
        Source = source;
        Target = target;
        Kind = kind;
    }

    /// <summary>Gets the graph instance that scopes this edge.</summary>
    public GraphReference<TGraphKey> Graph { get; }

    /// <summary>Gets the complete structural or independently mapped edge key.</summary>
    public TEdgeKey Key { get; }

    /// <summary>Gets the complete source key observed with this edge.</summary>
    public TNodeKey Source { get; }

    /// <summary>Gets the complete target key observed with this edge.</summary>
    public TNodeKey Target { get; }

    /// <summary>Gets the structural kind observed with this edge.</summary>
    public EdgeKind Kind { get; }

    /// <summary>Rejects default references with missing keys or an unknown structural kind.</summary>
    /// <exception cref="InvalidOperationException">A required key or kind is invalid.</exception>
    public void EnsureValid()
    {
        Graph.EnsureValid();

        if (Key is null
            || Source is null
            || Target is null
            || !EdgeKindRules.IsDefined(Kind))
        {
            throw new InvalidOperationException("The edge reference has invalid keys or kind.");
        }
    }

    /// <inheritdoc />
    public bool Equals(
        EdgeReference<TGraphKey, TNodeKey, TEdgeKey> other
    ) => Graph.Equals(other.Graph) && EqualityComparer<TEdgeKey>.Default.Equals(Key, other.Key);

    /// <inheritdoc />
    public override bool Equals(
        object? obj
    ) => obj is EdgeReference<TGraphKey, TNodeKey, TEdgeKey> other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(Graph, Key);

    /// <summary>Compares graph-scoped edge identity using CLR keys.</summary>
    public static bool operator ==(
        EdgeReference<TGraphKey, TNodeKey, TEdgeKey> left,
        EdgeReference<TGraphKey, TNodeKey, TEdgeKey> right
    ) => left.Equals(right);

    /// <summary>Compares graph-scoped edge identity for inequality using CLR keys.</summary>
    public static bool operator !=(
        EdgeReference<TGraphKey, TNodeKey, TEdgeKey> left,
        EdgeReference<TGraphKey, TNodeKey, TEdgeKey> right
    ) => !left.Equals(right);
}

/// <summary>Creates mapping-qualified equality for graph-scoped edge identities.</summary>
[PublicAPI]
public static class EdgeReference
{
    /// <summary>Creates reusable equality for mapped graph and edge identities.</summary>
    /// <typeparam name="TGraphKey">The complete mapped graph-instance key type.</typeparam>
    /// <typeparam name="TNodeKey">The complete mapped node key type.</typeparam>
    /// <typeparam name="TEdgeKey">The complete mapped edge key type.</typeparam>
    /// <param name="graphComparer">The qualified graph-key equality and hash implementation.</param>
    /// <param name="edgeComparer">The qualified edge-key equality and hash implementation.</param>
    /// <returns>A comparer that does not include descriptive endpoints in independent edge identity.</returns>
    /// <exception cref="ArgumentNullException">A comparer is null.</exception>
    public static IEqualityComparer<EdgeReference<TGraphKey, TNodeKey, TEdgeKey>>
        CreateComparer<TGraphKey, TNodeKey, TEdgeKey>(
            IEqualityComparer<TGraphKey> graphComparer,
            IEqualityComparer<TEdgeKey> edgeComparer
        )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        ArgumentNullException.ThrowIfNull(graphComparer);
        ArgumentNullException.ThrowIfNull(edgeComparer);

        return new ReferenceComparer<TGraphKey, TNodeKey, TEdgeKey>(graphComparer, edgeComparer);
    }

    /// <summary>Keeps qualified identity separate from the observed edge's endpoint description.</summary>
    private sealed class ReferenceComparer<TGraphKey, TNodeKey, TEdgeKey>
        : IEqualityComparer<EdgeReference<TGraphKey, TNodeKey, TEdgeKey>>
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        private readonly IEqualityComparer<TEdgeKey> _edgeComparer;
        private readonly IEqualityComparer<TGraphKey> _graphComparer;

        internal ReferenceComparer(
            IEqualityComparer<TGraphKey> graphComparer,
            IEqualityComparer<TEdgeKey> edgeComparer
        )
        {
            _graphComparer = graphComparer;
            _edgeComparer = edgeComparer;
        }

        public bool Equals(
            EdgeReference<TGraphKey, TNodeKey, TEdgeKey> x,
            EdgeReference<TGraphKey, TNodeKey, TEdgeKey> y
        ) => x.Graph.Equals(y.Graph, _graphComparer) && _edgeComparer.Equals(x.Key, y.Key);

        public int GetHashCode(
            EdgeReference<TGraphKey, TNodeKey, TEdgeKey> obj
        ) => HashCode.Combine(
            obj.Graph.GetHashCode(_graphComparer),
            obj.Key is null
                ? 0
                : _edgeComparer.GetHashCode(obj.Key));
    }
}
