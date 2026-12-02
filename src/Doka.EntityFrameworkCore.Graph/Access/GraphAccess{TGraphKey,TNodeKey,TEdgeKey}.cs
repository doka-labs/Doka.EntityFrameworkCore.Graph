namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Preserves the canonical instance, node and edge key types of one graph definition.</summary>
/// <typeparam name="TGraphKey">The complete mapped graph-instance key type.</typeparam>
/// <typeparam name="TNodeKey">The complete mapped node-key type.</typeparam>
/// <typeparam name="TEdgeKey">The structural simple-edge key or independent multigraph edge-key type.</typeparam>
[PublicAPI]
public abstract class GraphAccess<TGraphKey, TNodeKey, TEdgeKey> : GraphAccess
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    /// <summary>Binds a complete instance key without reading graph data or creating database objects.</summary>
    /// <param name="key">The complete graph-instance key within this definition and host binding.</param>
    /// <returns>A typed scope borrowing the same context rental.</returns>
    /// <remarks>
    /// Keys must retain stable value semantics. A fixed instance uses its declared key equality;
    /// a fixed logical key has no database scope column whose collation could be inferred here.
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="key" /> is null.</exception>
    /// <exception cref="ArgumentException">The key differs from this definition's fixed instance key.</exception>
    /// <exception cref="InvalidOperationException">The host context has not bound this access object.</exception>
    /// <exception cref="GraphException">
    /// The original context rental has ended (<see cref="GraphErrorCode.LifetimeExpired" />).
    /// </exception>
    public GraphScope<TGraphKey, TNodeKey, TEdgeKey> InGraph(
        TGraphKey key
    )
    {
        ArgumentNullException.ThrowIfNull(key);
        var binding = Binding;
        binding.Validate();

        if (binding.Descriptor.FixedInstanceKey is { } fixedKey)
        {
            var matches = binding.Descriptor.GraphKeyComparer is { } comparer
                ? comparer.Equals(key, fixedKey.UntypedValue)
                : EqualityComparer<TGraphKey>.Default.Equals(key, fixedKey.Require<TGraphKey>());

            if (!matches)
            {
                throw new ArgumentException(
                    "The key does not identify this definition's fixed graph instance.",
                    nameof(key));
            }
        }

        return new GraphScope<TGraphKey, TNodeKey, TEdgeKey>(binding, key);
    }

    /// <summary>Rejects a compile-successful access definition with incompatible canonical model keys.</summary>
    private protected sealed override void ValidateBinding(
        GraphBinding binding
    )
    {
        base.ValidateBinding(binding);
        var descriptor = binding.Descriptor;

        if (descriptor.GraphKeyType != typeof(TGraphKey)
            || descriptor.NodeKeyType != typeof(TNodeKey)
            || descriptor.EdgeKeyType != typeof(TEdgeKey))
        {
            throw new GraphMappingException(
                GraphMappingFailureReason.CanonicalKeyTypeMismatch,
                "The graph access key types do not match the qualified model's canonical key types.");
        }
    }
}
