namespace Doka.Graph;

/// <summary>Identifies a simple edge by its complete endpoints and structural kind.</summary>
/// <typeparam name="TNodeKey">The complete mapped node-key type.</typeparam>
/// <remarks>
/// Directed endpoint order matters; undirected endpoint order does not. No ordering, serialization,
/// or componentwise minimum of a key is required. This key is scoped by its graph reference.
/// Ordinary equality is CLR value equality; persisted identity needs qualified mapping equality.
/// Key values and their equality rules must remain stable while retained in a collection.
/// </remarks>
[PublicAPI]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public readonly struct SimpleEdgeKey<TNodeKey> : IEquatable<SimpleEdgeKey<TNodeKey>>
    where TNodeKey : notnull
{
    /// <summary>Creates a structural edge key while preserving the supplied endpoint representation.</summary>
    /// <param name="first">The source of a directed edge or first supplied undirected endpoint.</param>
    /// <param name="second">The target of a directed edge or second supplied undirected endpoint.</param>
    /// <param name="kind">The structural edge kind.</param>
    /// <exception cref="ArgumentNullException">An endpoint is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="kind" /> is unknown.</exception>
    public SimpleEdgeKey(
        TNodeKey first,
        TNodeKey second,
        EdgeKind kind
    )
    {
        ArgumentNullException.ThrowIfNull(first);
        ArgumentNullException.ThrowIfNull(second);

        EdgeKindRules.Validate(kind, nameof(kind));

        First = first;
        Second = second;
        Kind = kind;
    }

    /// <summary>Gets the first supplied complete endpoint without canonical reordering.</summary>
    public TNodeKey First { get; }

    /// <summary>Gets the second supplied complete endpoint without canonical reordering.</summary>
    public TNodeKey Second { get; }

    /// <summary>Gets the structural kind that is part of this simple edge's identity.</summary>
    public EdgeKind Kind { get; }

    /// <summary>Rejects missing endpoint keys or an unknown kind at a use boundary.</summary>
    /// <remarks>This does not check the graph definition's self-loop rule.</remarks>
    /// <exception cref="InvalidOperationException">An endpoint or structural kind is invalid.</exception>
    public void EnsureValid()
    {
        if (First is null
            || Second is null
            || !EdgeKindRules.IsDefined(Kind))
        {
            throw new InvalidOperationException("The simple edge key has invalid endpoints or kind.");
        }
    }

    /// <inheritdoc />
    public bool Equals(
        SimpleEdgeKey<TNodeKey> other
    ) => Equals(other, EqualityComparer<TNodeKey>.Default);

    /// <inheritdoc />
    public override bool Equals(
        object? obj
    ) => obj is SimpleEdgeKey<TNodeKey> other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => GetHashCode(EqualityComparer<TNodeKey>.Default);

    /// <summary>Compares simple-edge identity using CLR node-key equality.</summary>
    public static bool operator ==(
        SimpleEdgeKey<TNodeKey> left,
        SimpleEdgeKey<TNodeKey> right
    ) => left.Equals(right);

    /// <summary>Compares simple-edge identity for inequality using CLR node-key equality.</summary>
    public static bool operator !=(
        SimpleEdgeKey<TNodeKey> left,
        SimpleEdgeKey<TNodeKey> right
    ) => !left.Equals(right);

    /// <summary>Uses complete endpoint equality rather than inventing an ordering over host keys.</summary>
    /// <remarks>The constrained comparer preserves concrete default dispatch and arbitrary mapped equality.</remarks>
    internal bool Equals<TComparer>(
        SimpleEdgeKey<TNodeKey> other,
        TComparer comparer
    )
        where TComparer : IEqualityComparer<TNodeKey> => Kind == other.Kind
        && ((comparer.Equals(First, other.First) && comparer.Equals(Second, other.Second))
            || (Kind is EdgeKind.Undirected
                && comparer.Equals(First, other.Second)
                && comparer.Equals(Second, other.First)));

    /// <summary>Preserves the same symmetry as equality, without treating a hash as identity.</summary>
    internal int GetHashCode<TComparer>(
        TComparer comparer
    )
        where TComparer : IEqualityComparer<TNodeKey>
    {
        var firstHash = First is null
            ? 0
            : comparer.GetHashCode(First);

        var secondHash = Second is null
            ? 0
            : comparer.GetHashCode(Second);

        // WHY: Both terms are symmetric, and the sum avoids canceling every self-loop to zero.
        // Hashes never order or identify endpoints; equality compares complete keys on collision.
        return Kind is EdgeKind.Undirected
            ? HashCode.Combine(Kind, unchecked(firstHash + secondHash), firstHash ^ secondHash)
            : HashCode.Combine(Kind, firstHash, secondHash);
    }
}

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
