namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Identifies a graph definition whose access is bound to a host context rental.</summary>
/// <remarks>
/// Obtain access through <c>context.Graph&lt;TAccess&gt;()</c>. The host owns and disposes the context.
/// Access objects follow EF's rule against overlapping operations on the same context.
/// </remarks>
[PublicAPI]
public abstract class GraphAccess
{
    private GraphBinding? _binding;

    /// <summary>Gets the existing context binding and rejects directly constructed, unbound access.</summary>
    private protected GraphBinding Binding => _binding
        ?? throw new InvalidOperationException("Obtain graph access from the host context's Graph<TAccess>() method.");

    /// <summary>Binds a newly constructed access object once, after its typed model has been qualified.</summary>
    internal void Bind(
        GraphBinding binding
    )
    {
        if (_binding is not null)
        {
            throw new InvalidOperationException("Graph access is already bound to a context.");
        }

        binding.Validate();
        ValidateBinding(binding);
        _binding = binding;
    }

    /// <summary>Checks that the immutable descriptor belongs to this exact access definition.</summary>
    private protected virtual void ValidateBinding(
        GraphBinding binding
    )
    {
        if (binding.Descriptor.AccessType != GetType())
        {
            throw new GraphMappingException("The graph descriptor belongs to another access definition.");
        }
    }
}

/// <summary>Binds instance and node keys for a simple graph using the shared structural edge key.</summary>
/// <typeparam name="TGraphKey">The complete mapped graph-instance key type.</typeparam>
/// <typeparam name="TNodeKey">The complete mapped node-key type.</typeparam>
[PublicAPI]
public abstract class GraphAccess<TGraphKey, TNodeKey>
    : GraphAccess<TGraphKey, TNodeKey, SimpleEdgeKey<TNodeKey>>
    where TGraphKey : notnull
    where TNodeKey : notnull;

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
