namespace Doka.Graph;

/// <summary>Creates mapping-qualified equality for complete node references.</summary>
[PublicAPI]
public static class NodeReference
{
    /// <summary>Creates reusable equality for this mapping's complete graph and node identity.</summary>
    /// <typeparam name="TGraphKey">The complete mapped graph-instance key type.</typeparam>
    /// <typeparam name="TNodeKey">The complete mapped node key type.</typeparam>
    /// <param name="graphComparer">The qualified graph-key equality and hash implementation.</param>
    /// <param name="nodeComparer">The qualified node-key equality and hash implementation.</param>
    /// <returns>A comparer that retains the supplied equality rules without retaining graph entities.</returns>
    /// <exception cref="ArgumentNullException">A comparer is null.</exception>
    public static IEqualityComparer<NodeReference<TGraphKey, TNodeKey>> CreateComparer<TGraphKey, TNodeKey>(
        IEqualityComparer<TGraphKey> graphComparer,
        IEqualityComparer<TNodeKey> nodeComparer
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
    {
        ArgumentNullException.ThrowIfNull(graphComparer);
        ArgumentNullException.ThrowIfNull(nodeComparer);

        return new ReferenceComparer<TGraphKey, TNodeKey>(graphComparer, nodeComparer);
    }

    /// <summary>Composes qualified key rules once instead of capturing comparers in every node value.</summary>
    private sealed class ReferenceComparer<TGraphKey, TNodeKey> : IEqualityComparer<NodeReference<TGraphKey, TNodeKey>>
        where TGraphKey : notnull
        where TNodeKey : notnull
    {
        private readonly IEqualityComparer<TGraphKey> _graphComparer;
        private readonly IEqualityComparer<TNodeKey> _nodeComparer;

        internal ReferenceComparer(
            IEqualityComparer<TGraphKey> graphComparer,
            IEqualityComparer<TNodeKey> nodeComparer
        )
        {
            _graphComparer = graphComparer;
            _nodeComparer = nodeComparer;
        }

        public bool Equals(
            NodeReference<TGraphKey, TNodeKey> x,
            NodeReference<TGraphKey, TNodeKey> y
        ) => x.Graph.Equals(y.Graph, _graphComparer) && _nodeComparer.Equals(x.Key, y.Key);

        public int GetHashCode(
            NodeReference<TGraphKey, TNodeKey> obj
        ) => HashCode.Combine(
            obj.Graph.GetHashCode(_graphComparer),
            obj.Key is null
                ? 0
                : _nodeComparer.GetHashCode(obj.Key));
    }
}
