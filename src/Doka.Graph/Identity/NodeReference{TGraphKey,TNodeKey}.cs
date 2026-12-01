namespace Doka.Graph;

/// <summary>Identifies a node by its graph instance and complete node key without a host-entity payload.</summary>
/// <typeparam name="TGraphKey">The complete mapped graph-instance key type.</typeparam>
/// <typeparam name="TNodeKey">The complete node key, including resource kind when required.</typeparam>
/// <remarks>
/// Ordinary equality is CLR value equality. Mapping-qualified consumers must use a compatible
/// comparer for both keys. The supplied graph value preserves its exact bound domain or its relative
/// local meaning; a definition or store is never inferred from a local key.
/// Key values and their equality rules must remain stable while retained in a collection.
/// </remarks>
[PublicAPI]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public readonly struct NodeReference<TGraphKey, TNodeKey> : IEquatable<NodeReference<TGraphKey, TNodeKey>>
    where TGraphKey : notnull
    where TNodeKey : notnull
{
    /// <summary>Creates a node address in an explicitly supplied graph instance.</summary>
    /// <param name="graph">The graph instance in the bound definition and store.</param>
    /// <param name="key">The complete node key.</param>
    /// <exception cref="ArgumentNullException"><paramref name="key" /> is null.</exception>
    /// <exception cref="InvalidOperationException"><paramref name="graph" /> has an invalid default key.</exception>
    public NodeReference(
        GraphReference<TGraphKey> graph,
        TNodeKey key
    )
    {
        graph.EnsureValid();
        ArgumentNullException.ThrowIfNull(key);
        Graph = graph;
        Key = key;
    }

    /// <summary>Gets the graph instance that scopes this node.</summary>
    public GraphReference<TGraphKey> Graph { get; }

    /// <summary>Gets the complete mapped node key.</summary>
    public TNodeKey Key { get; }

    /// <summary>Rejects default references with a missing graph key or node key at a use boundary.</summary>
    /// <exception cref="InvalidOperationException">A required key is null.</exception>
    public void EnsureValid()
    {
        Graph.EnsureValid();

        if (Key is null)
        {
            throw new InvalidOperationException("The node reference has no key.");
        }
    }

    /// <inheritdoc />
    public bool Equals(
        NodeReference<TGraphKey, TNodeKey> other
    ) => Graph.Equals(other.Graph) && EqualityComparer<TNodeKey>.Default.Equals(Key, other.Key);

    /// <inheritdoc />
    public override bool Equals(
        object? obj
    ) => obj is NodeReference<TGraphKey, TNodeKey> other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(Graph, Key);

    /// <summary>Compares complete node addresses using CLR key equality.</summary>
    public static bool operator ==(
        NodeReference<TGraphKey, TNodeKey> left,
        NodeReference<TGraphKey, TNodeKey> right
    ) => left.Equals(right);

    /// <summary>Compares complete node addresses for inequality using CLR key equality.</summary>
    public static bool operator !=(
        NodeReference<TGraphKey, TNodeKey> left,
        NodeReference<TGraphKey, TNodeKey> right
    ) => !left.Equals(right);
}
