namespace Doka.Graph;

/// <summary>Creates mapping-qualified equality for graph-instance references.</summary>
[PublicAPI]
public static class GraphReference
{
    /// <summary>Creates reusable equality for the graph's qualified mapped key domain.</summary>
    /// <typeparam name="TGraphKey">The complete mapped graph-instance key type.</typeparam>
    /// <param name="keyComparer">The qualified key equality and compatible hash implementation.</param>
    /// <returns>A comparer preserving exact domain equality and the supplied key comparison.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="keyComparer" /> is null.</exception>
    public static IEqualityComparer<GraphReference<TGraphKey>> CreateComparer<TGraphKey>(
        IEqualityComparer<TGraphKey> keyComparer
    )
        where TGraphKey : notnull
    {
        ArgumentNullException.ThrowIfNull(keyComparer);

        return new ReferenceComparer<TGraphKey>(keyComparer);
    }

    /// <summary>Composes mapped instance equality once while each value shares only its immutable domain.</summary>
    private sealed class ReferenceComparer<TGraphKey> : IEqualityComparer<GraphReference<TGraphKey>>
        where TGraphKey : notnull
    {
        private readonly IEqualityComparer<TGraphKey> _keyComparer;

        internal ReferenceComparer(
            IEqualityComparer<TGraphKey> keyComparer
        )
        {
            _keyComparer = keyComparer;
        }

        public bool Equals(
            GraphReference<TGraphKey> x,
            GraphReference<TGraphKey> y
        ) => x.Equals(y, _keyComparer);

        public int GetHashCode(
            GraphReference<TGraphKey> obj
        ) => obj.GetHashCode(_keyComparer);
    }
}
