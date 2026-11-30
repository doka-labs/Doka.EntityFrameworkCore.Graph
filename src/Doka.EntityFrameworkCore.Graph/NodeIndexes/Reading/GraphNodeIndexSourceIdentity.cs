namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Borrows the existing native graph identity authority for cross-source index projections.</summary>
internal abstract class GraphNodeIndexSourceIdentity<TNodeKey>
    where TNodeKey : notnull
{
    /// <summary>Gets every structural node population that can claim the selected index participant.</summary>
    internal abstract IReadOnlyList<GraphSourceDescriptor> Sources { get; }

    /// <summary>Gets the graph-scoped native population without applying index participation predicates.</summary>
    internal abstract IQueryable Root(
        GraphSourceDescriptor source
    );

    /// <summary>Projects the preferred stored representative and native physical identity ambiguity together.</summary>
    internal abstract (Expression Key, Expression Claims) Endpoint(
        GraphKeyDescriptor key,
        Expression row
    );

    /// <summary>Qualifies native graph-domain comparisons while borrowing the caller's existing read session.</summary>
    internal abstract ValueTask QualifyAsync(
        GraphRelationalReadSession session,
        GraphRelationalReadPlatform platform,
        CancellationToken cancellationToken
    );

    /// <summary>Closes the graph's qualified mapped key types without creating another read session.</summary>
    internal static GraphNodeIndexSourceIdentity<TNodeKey> Create(
        GraphBinding binding,
        GraphInstanceKey graphKey
    )
    {
        var factory = typeof(GraphNodeIndexSourceIdentity<TNodeKey>)
            .GetMethods(BindingFlags.NonPublic | BindingFlags.Static)
            .Single(method => method.Name == nameof(CreateTyped))
            .MakeGenericMethod(binding.Descriptor.GraphKeyType, binding.Descriptor.EdgeKeyType)
            .CreateDelegate<Func<GraphBinding, GraphInstanceKey, GraphNodeIndexSourceIdentity<TNodeKey>>>();

        return factory(binding, graphKey);
    }

    private static Typed<TGraphKey, TEdgeKey> CreateTyped<TGraphKey, TEdgeKey>(
        GraphBinding binding,
        GraphInstanceKey graphKey
    )
        where TGraphKey : notnull
        where TEdgeKey : notnull
    {
        var execution = new GraphExecutionBinding<TGraphKey>(
            binding,
            new GraphReference<TGraphKey>(binding.ReferenceDomain, graphKey.Require<TGraphKey>()),
            null);

        var request = new GraphReadRequest<TGraphKey, TNodeKey, TEdgeKey>(execution, true, [], [], [], []);

        return new Typed<TGraphKey, TEdgeKey>(
            new GraphRelationalIdentityResolution<TGraphKey, TNodeKey, TEdgeKey>(
                request));
    }

    private sealed class Typed<TGraphKey, TEdgeKey> : GraphNodeIndexSourceIdentity<TNodeKey>
        where TGraphKey : notnull
        where TEdgeKey : notnull
    {
        private readonly GraphRelationalIdentityResolution<TGraphKey, TNodeKey, TEdgeKey> _identity;

        internal Typed(
            GraphRelationalIdentityResolution<TGraphKey, TNodeKey, TEdgeKey> identity
        )
        {
            _identity = identity;
        }

        internal override IReadOnlyList<GraphSourceDescriptor> Sources => _identity.Nodes;

        internal override IQueryable Root(
            GraphSourceDescriptor source
        ) => _identity.Root(source);

        internal override (Expression Key, Expression Claims) Endpoint(
            GraphKeyDescriptor key,
            Expression row
        )
        {
            // WHY: Native membership, preferred stored representatives and physical alias ambiguity share
            // the exact authority used by ordinary traversal; no CLR collation or per-node lookup is introduced.
            var endpoint = _identity.Endpoint(key, row);

            return (endpoint.Key, endpoint.Claims);
        }

        internal override ValueTask QualifyAsync(
            GraphRelationalReadSession session,
            GraphRelationalReadPlatform platform,
            CancellationToken cancellationToken
        ) => _identity.QualifyNativeDomainsAsync(session, platform, cancellationToken);
    }
}
