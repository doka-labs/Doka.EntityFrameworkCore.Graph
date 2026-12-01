namespace Doka.Graph;

/// <summary>Creates mapping-qualified equality for structural simple-edge keys.</summary>
[PublicAPI]
public static class SimpleEdgeKey
{
    /// <summary>Creates reusable edge identity equality using a qualified complete-node comparer.</summary>
    /// <typeparam name="TNodeKey">The complete mapped node key type.</typeparam>
    /// <param name="nodeComparer">The qualified node equality and compatible hash implementation.</param>
    /// <returns>A comparer preserving directed order and undirected symmetry.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="nodeComparer" /> is null.</exception>
    public static IEqualityComparer<SimpleEdgeKey<TNodeKey>> CreateComparer<TNodeKey>(
        IEqualityComparer<TNodeKey> nodeComparer
    )
        where TNodeKey : notnull
    {
        ArgumentNullException.ThrowIfNull(nodeComparer);

        return new EdgeComparer<TNodeKey>(nodeComparer);
    }

    /// <summary>Reuses the same identity and hash functions for mapping-qualified collections.</summary>
    private sealed class EdgeComparer<TNodeKey> : IEqualityComparer<SimpleEdgeKey<TNodeKey>>
        where TNodeKey : notnull
    {
        private readonly IEqualityComparer<TNodeKey> _nodeComparer;

        internal EdgeComparer(
            IEqualityComparer<TNodeKey> nodeComparer
        )
        {
            _nodeComparer = nodeComparer;
        }

        public bool Equals(
            SimpleEdgeKey<TNodeKey> x,
            SimpleEdgeKey<TNodeKey> y
        ) => x.Equals(y, _nodeComparer);

        public int GetHashCode(
            SimpleEdgeKey<TNodeKey> obj
        ) => obj.GetHashCode(_nodeComparer);
    }
}
