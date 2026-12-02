namespace Doka.EntityFrameworkCore.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
// WHY: This type exchanges mapped column values, which carry the CLR types of different EF Core properties; EF Core and
// ADO.NET accept them only as object.
internal static partial class GraphRelationalAdjacencyState
{
    private static async ValueTask<ulong> NodeAsync(
        GraphRelationalMutationStore store,
        ulong generation,
        GraphRelationalMutationRow node,
        bool allowAllocation,
        CancellationToken cancellationToken
    )
    {
        await GraphRelationalMutationRows
            .CaptureKeysAsync(store, node, cancellationToken)
            .ConfigureAwait(false);

        var table = Table(store, GraphAdjacencyTableRole.CompactNode);
        var key = node.Source.Key!;
        var canonical = await store
            .ReadKeyAsync(node, key, cancellationToken)
            .ConfigureAwait(false);

        var identity = Scope(store, table, generation);
        AddCanonical(identity, table, "N", canonical.Split(key));
        var values = new Dictionary<IProperty, object?>(identity);
        AddEndpoint(store, values, node, GraphAdjacencyEndpointSide.Node);

        return await MapAsync(
                store,
                table,
                identity,
                values,
                "Node",
                allowAllocation,
                cancellationToken)
            .ConfigureAwait(false);
    }

    private static async ValueTask<ulong> OriginalAsync(
        GraphRelationalMutationStore store,
        ulong generation,
        GraphRelationalMutationRow original,
        bool allowAllocation,
        CancellationToken cancellationToken
    )
    {
        var table = Table(store, GraphAdjacencyTableRole.CompactOriginal);
        var values = OriginalValues(store, table, generation, original, null);
        var identity = new Dictionary<IProperty, object?>(values);

        return await MapAsync(
                store,
                table,
                identity,
                values,
                "Original",
                allowAllocation,
                cancellationToken)
            .ConfigureAwait(false);
    }

    private static async ValueTask<ulong?> FindOriginalAsync(
        GraphRelationalMutationStore store,
        ulong generation,
        GraphRelationalMutationRow original,
        CancellationToken cancellationToken
    )
    {
        var table = Table(store, GraphAdjacencyTableRole.CompactOriginal);
        using var found = await FindAsync(
                store,
                table,
                OriginalValues(store, table, generation, original, null),
                cancellationToken)
            .ConfigureAwait(false);

        return found is null
            ? null
            : Number(found, "Original");
    }

    private static ValueTask<ulong> MapAsync(
        GraphRelationalMutationStore store,
        GraphSourceDescriptor table,
        IReadOnlyDictionary<IProperty, object?> identity,
        IReadOnlyDictionary<IProperty, object?> values,
        string generated,
        bool allowAllocation,
        CancellationToken cancellationToken
    ) => GraphAdjacencyMaintenance.ResolveCompactAsync(
        new RelationalCompactRows(store, table, identity, values, generated),
        allowAllocation,
        cancellationToken);

    private static async Task RemoveNodeAsync(
        GraphRelationalMutationStore store,
        ulong generation,
        GraphRelationalMutationRow node,
        CancellationToken cancellationToken
    )
    {
        var table = Table(store, GraphAdjacencyTableRole.CompactNode);
        var key = node.Source.Key!;
        var canonical = node.TryGetKey(key, out var before)
            ? GraphSourceKey.FromTracked(key.CanonicalType, before!)
            : await store
                .ReadKeyAsync(node, key, cancellationToken)
                .ConfigureAwait(false);

        var identity = Scope(store, table, generation);
        AddCanonical(identity, table, "N", canonical.Split(key));
        await DeleteMatchingAsync(store, table, identity, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>Withdraws surviving retired arc dependencies before their compact node can cascade away.</summary>
    private static async Task WithdrawRetiredNodeAsync(
        GraphRelationalMutationStore store,
        ulong generation,
        GraphRelationalMutationRow node,
        bool deleting,
        CancellationToken cancellationToken
    )
    {
        if (deleting)
        {
            // WHY: A physical node cascade can reach originals whose retired arcs were already
            // removed by cleanup. Their remaining owners can still restrict the original-map
            // cascade. The existing strong node-retirement boundary withdraws this inactive
            // scope's original dependencies without guessing endpoints from incomplete arcs.
            await GraphAdjacencyMaintenance
                .RetireAsync(
                    new RelationalRetirementRows(store, generation),
                    GraphAdjacencyRetirementScope.OriginalDependencies,
                    cancellationToken)
                .ConfigureAwait(false);
        }

        if (!Has(store, GraphAdjacencyTableRole.CompactNode))
        {
            return;
        }

        var map = Table(store, GraphAdjacencyTableRole.CompactNode);
        var key = node.Source.Key!;
        var canonical = node.TryGetKey(key, out var before)
            ? GraphSourceKey.FromTracked(key.CanonicalType, before!)
            : await store
                .ReadKeyAsync(node, key, cancellationToken)
                .ConfigureAwait(false);

        var identity = Scope(store, map, generation);
        AddCanonical(identity, map, "N", canonical.Split(key));
        using var retained = await FindAsync(store, map, identity, cancellationToken)
            .ConfigureAwait(false);

        if (retained is null)
        {
            return;
        }

        var witness = new Dictionary<IProperty, object?>(identity);
        AddEndpoint(store, witness, node, GraphAdjacencyEndpointSide.Node);

        if (!await store
            .MatchAsync(retained, witness, cancellationToken)
            .ConfigureAwait(false))
        {
            throw Invalid("A retired compact node has a different complete native physical witness.");
        }

        var compact = Number(retained, "Node");
        await GraphAdjacencyMaintenance
            .WithdrawNodeAsync(
                new RelationalRetiringNodeWithdrawal(
                    store,
                    generation,
                    map,
                    identity),
                compact,
                cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Copies selected principal witnesses and only fills canonical slots not already covered by an anchor.
    /// </summary>
    private static void AddEndpoint(
        GraphRelationalMutationStore store,
        Dictionary<IProperty, object?> values,
        GraphRelationalMutationRow node,
        GraphAdjacencyEndpointSide side
    )
    {
        var reader = new RelationalRowValues(store, null, node);
        GraphAdjacencyRowEncoding.AddEndpoint(values, reader.Endpoint(side), reader);
    }

    private static void AddCanonical(
        Dictionary<IProperty, object?> values,
        GraphSourceDescriptor table,
        string prefix,
        object?[] parts
    ) => GraphAdjacencyRowEncoding.AddCanonical(
        values,
        prefix,
        parts,
        new RelationalRowValues(null, table, null));

    private static async ValueTask<GraphAdjacencyPublishedRow> PutExactAsync(
        GraphRelationalMutationStore store,
        GraphSourceDescriptor table,
        IReadOnlyDictionary<IProperty, object?> identity,
        IReadOnlyDictionary<IProperty, object?> values,
        CancellationToken cancellationToken
    )
    {
        using var existing = await FindAsync(store, table, identity, cancellationToken)
            .ConfigureAwait(false);

        if (existing is not null)
        {
            if (!await store
                .MatchAsync(existing, values, cancellationToken)
                .ConfigureAwait(false))
            {
                throw Invalid("A retained derived identity already contains another complete original witness.");
            }

            return new GraphAdjacencyPublishedRow(0, GraphAdjacencyEffectProof.Readback);
        }

        _ = await store
            .InsertAsync(table, values, [], cancellationToken)
            .ConfigureAwait(false);

        await RequireExactAsync(store, table, identity, values, cancellationToken)
            .ConfigureAwait(false);

        return new GraphAdjacencyPublishedRow(1, GraphAdjacencyEffectProof.Readback);
    }

    private static async Task RequireExactAsync(
        GraphRelationalMutationStore store,
        GraphSourceDescriptor table,
        IReadOnlyDictionary<IProperty, object?> identity,
        IReadOnlyDictionary<IProperty, object?> values,
        CancellationToken cancellationToken
    )
    {
        using var found = await FindAsync(store, table, identity, cancellationToken)
                .ConfigureAwait(false)
            ?? throw Invalid("A complete derived owner is missing from validated native coverage.");

        if (!await store
            .MatchAsync(found, values, cancellationToken)
            .ConfigureAwait(false))
        {
            throw Invalid("A stored derived owner differs from its actual complete original witness.");
        }
    }

    /// <summary>Keeps relational witness identities in the physical node-retirement backend.</summary>
    private readonly struct RelationalRetiringNodeWithdrawal : IGraphAdjacencyNodeWithdrawal
    {
        private readonly GraphRelationalMutationStore _store;
        private readonly ulong _generation;
        private readonly GraphSourceDescriptor _map;
        private readonly IReadOnlyDictionary<IProperty, object?> _identity;

        // WHY: Mapped values carry the CLR types of their EF Core properties, which differ within one map; EF Core and
        // ADO.NET exchange them as object.
        public RelationalRetiringNodeWithdrawal(
            GraphRelationalMutationStore store,
            ulong generation,
            GraphSourceDescriptor map,
            IReadOnlyDictionary<IProperty, object?> identity
        )
        {
            _store = store;
            _generation = generation;
            _map = map;
            _identity = identity;
        }

        public ValueTask RemoveIncidentAsync(
            ulong node,
            string endpoint,
            CancellationToken cancellationToken
        )
        {
            var arc = Table(
                _store,
                _store.Binding.Descriptor.IsMultigraph
                    ? GraphAdjacencyTableRole.MultiArc
                    : GraphAdjacencyTableRole.SimpleArc);

            var incident = Scope(_store, arc, _generation);
            incident.Add(Property(arc, endpoint), node);

            return new ValueTask(DeleteMatchingAsync(_store, arc, incident, cancellationToken));
        }

        public ValueTask RemoveNodeMapAsync(
            ulong node,
            CancellationToken cancellationToken
        ) => new(DeleteMatchingAsync(_store, _map, _identity, cancellationToken));
    }
}
