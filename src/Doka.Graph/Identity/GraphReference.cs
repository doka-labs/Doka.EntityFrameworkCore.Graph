namespace Doka.Graph;

/// <summary>Identifies a graph instance in a complete bound domain or as an explicitly relative local value.</summary>
/// <typeparam name="TGraphKey">The complete mapped graph-instance key type.</typeparam>
/// <remarks>
/// Ordinary equality uses CLR value equality. Persistence consumers use their mapping-qualified
/// comparer. Bound values also retain their definition and qualified store-address namespace without
/// holding a context or connection. A relative value is equal only to another relative value, never
/// to every bound domain. A default reference with a null key is invalid at use boundaries.
/// Keys must have stable value semantics while retained; this wrapper does not freeze a referenced key object.
/// </remarks>
[PublicAPI]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public readonly struct GraphReference<TGraphKey> : IEquatable<GraphReference<TGraphKey>>
    where TGraphKey : notnull
{
    /// <summary>Creates an explicitly relative local reference without a definition or store binding.</summary>
    /// <param name="key">The complete graph-instance key.</param>
    /// <exception cref="ArgumentNullException"><paramref name="key" /> is null.</exception>
    public GraphReference(
        TGraphKey key
    )
    {
        ArgumentNullException.ThrowIfNull(key);
        Key = key;
        Domain = null;
    }

    /// <summary>Creates a complete address using the provider's already qualified immutable domain.</summary>
    internal GraphReference(
        GraphReferenceDomain domain,
        TGraphKey key
    ) : this(key)
    {
        ArgumentNullException.ThrowIfNull(domain);
        Domain = domain;
    }

    /// <summary>Gets the shared complete domain, or null for an explicitly relative local value.</summary>
    internal GraphReferenceDomain? Domain { get; }

    /// <summary>Gets the complete mapped graph-instance key.</summary>
    public TGraphKey Key { get; }

    /// <summary>Rejects an uninitialized reference whose reference-type key is null.</summary>
    /// <remarks>Zero-valued value-type keys are not inherently invalid and remain accepted.</remarks>
    /// <exception cref="InvalidOperationException">The key is null.</exception>
    public void EnsureValid()
    {
        if (Key is null)
        {
            throw new InvalidOperationException("The graph reference has no key.");
        }
    }

    /// <inheritdoc />
    public bool Equals(
        GraphReference<TGraphKey> other
    ) => Equals(other, EqualityComparer<TGraphKey>.Default);

    /// <inheritdoc />
    public override bool Equals(
        object? obj
    ) => obj is GraphReference<TGraphKey> other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => GetHashCode(EqualityComparer<TGraphKey>.Default);

    /// <summary>Applies one complete-domain rule before comparing this mapping's instance keys.</summary>
    internal bool Equals(
        GraphReference<TGraphKey> other,
        IEqualityComparer<TGraphKey> keyComparer
    ) => Equals(Domain, other.Domain) && keyComparer.Equals(Key, other.Key);

    /// <summary>Hashes the same complete domain and qualified instance key used by equality.</summary>
    internal int GetHashCode(
        IEqualityComparer<TGraphKey> keyComparer
    )
    {
        var keyHash = Key is null
            ? 0
            : keyComparer.GetHashCode(Key);

        // WHY: Relative values keep their existing key hash; bound values additionally include their domain.
        return Domain is null
            ? keyHash
            : HashCode.Combine(Domain, keyHash);
    }

    /// <summary>Compares references using CLR key equality within their bound definition and store.</summary>
    public static bool operator ==(
        GraphReference<TGraphKey> left,
        GraphReference<TGraphKey> right
    ) => left.Equals(right);

    /// <summary>Compares references for inequality using CLR key equality.</summary>
    public static bool operator !=(
        GraphReference<TGraphKey> left,
        GraphReference<TGraphKey> right
    ) => !left.Equals(right);
}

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
