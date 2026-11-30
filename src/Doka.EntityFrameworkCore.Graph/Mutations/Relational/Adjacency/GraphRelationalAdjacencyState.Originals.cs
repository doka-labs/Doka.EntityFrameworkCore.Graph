namespace Doka.EntityFrameworkCore.Graph;

// WHY: This type exchanges mapped column values, which carry the CLR types of different EF Core properties; EF Core and
// ADO.NET accept them only as object.
internal static partial class GraphRelationalAdjacencyState
{
    /// <summary>Builds native orientations from the existing shared structural contract.</summary>
    private static async ValueTask<long> PutOriginalAsync(
        GraphRelationalMutationStore store,
        ulong generation,
        GraphRelationalMutationRow original,
        CancellationToken cancellationToken,
        bool createMissingNodes = false
    )
    {
        using var endpoints = await EndpointsAsync(store, original, cancellationToken)
            .ConfigureAwait(false);

        return await GraphAdjacencyMaintenance
            .PublishOriginalAsync<RelationalPublicationRows, GraphAdjacencyPublishedRow>(
                new RelationalPublicationRows(
                    store,
                    generation,
                    original,
                    endpoints,
                    createMissingNodes),
                createMissingNodes
                    ? GraphAdjacencyGenerationParticipation.Partial
                    : GraphAdjacencyGenerationParticipation.Complete,
                cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>Checks exact owner payloads and both orientations without granting a missing row coverage.</summary>
    private static async ValueTask RequireOriginalAsync(
        GraphRelationalMutationStore store,
        ulong generation,
        GraphRelationalMutationRow original,
        CancellationToken cancellationToken
    )
    {
        using var endpoints = await EndpointsAsync(store, original, cancellationToken)
            .ConfigureAwait(false);

        var references = await GraphAdjacencyMaintenance
            .ResolveReferencesAsync(
                new RelationalPublicationRows(store, generation, original, endpoints, false, false),
                cancellationToken)
            .ConfigureAwait(false);

        _ = await GraphAdjacencyMaintenance
            .ReadContributionAsync(
                new RelationalContributionRows(store, generation, original, endpoints),
                references,
                cancellationToken)
            .ConfigureAwait(false);
    }

    private static ValueTask RemoveOriginalAsync(
        GraphRelationalMutationStore store,
        ulong generation,
        GraphRelationalMutationRow original,
        CancellationToken cancellationToken,
        GraphAdjacencyGenerationParticipation participation = GraphAdjacencyGenerationParticipation.Complete
    ) => GraphAdjacencyMaintenance.WithdrawOriginalAsync<RelationalWithdrawalRows, ulong?>(
        new RelationalWithdrawalRows(store, generation, original),
        participation,
        participation is GraphAdjacencyGenerationParticipation.Retiring
            ? GraphAdjacencyWithdrawalIntent.Retiring
            : GraphAdjacencyWithdrawalIntent.PreparedAfterHost,
        cancellationToken);

    private static Dictionary<IProperty, object?> ArcValues(
        GraphRelationalMutationStore store,
        GraphSourceDescriptor arc,
        ulong generation,
        GraphRelationalMutationRow original,
        ulong? compact,
        Endpoints endpoints,
        ulong? from,
        ulong? to,
        int orientation
    )
    {
        var values = OriginalValues(store, arc, generation, original, compact);
        GraphAdjacencyRowEncoding.AddArc(
            values,
            endpoints.Kind,
            endpoints.Arcs,
            orientation,
            from is not null,
            from,
            to,
            new RelationalRowValues(store, arc, endpoints.From),
            new RelationalRowValues(store, arc, endpoints.To));

        return values;
    }

    private static Dictionary<IProperty, object?> OwnerIdentity(
        GraphRelationalMutationStore store,
        GraphSourceDescriptor table,
        ulong generation,
        GraphRelationalMutationRow original,
        ulong? compact
    )
    {
        var values = Scope(store, table, generation);

        if (store.Binding.Descriptor.IsMultigraph)
        {
            AddLogical(values, table, original);
        }
        else if (compact is { } number)
        {
            values.Add(Property(table, "Original"), number);
        }
        else
        {
            AddOriginalWitness(store, values, table, original);
        }

        return values;
    }

    private static Dictionary<IProperty, object?> OriginalValues(
        GraphRelationalMutationStore store,
        GraphSourceDescriptor table,
        ulong generation,
        GraphRelationalMutationRow original,
        ulong? compact
    )
    {
        var values = Scope(store, table, generation);
        var decoder = compact is null
            ? store.Binding.Descriptor.Adjacency!.Originals.Single(item =>
                item.SourcePaths.Contains(original.Source.Path))
            : null;

        var reader = new RelationalRowValues(store, table, original);
        GraphAdjacencyRowEncoding.AddOriginalHeader(
            values,
            store.Binding.Descriptor.IsMultigraph,
            compact,
            table.Metadata.FindProperty("Original"),
            decoder,
            reader);

        if (decoder is not null)
        {
            GraphAdjacencyRowEncoding.AddOriginalWitness(values, decoder, reader);
        }

        return values;
    }

    private static void AddLogical(
        Dictionary<IProperty, object?> values,
        GraphSourceDescriptor table,
        GraphRelationalMutationRow original
    )
    {
        var reader = new RelationalRowValues(null, table, original);
        GraphAdjacencyRowEncoding.AddCanonical(values, "L", reader.CanonicalValues(), reader);
    }

    private static void AddOriginalWitness(
        GraphRelationalMutationStore store,
        Dictionary<IProperty, object?> values,
        GraphSourceDescriptor table,
        GraphRelationalMutationRow original
    )
    {
        var decoder = store.Binding.Descriptor.Adjacency!.Originals.Single(item =>
            item.SourcePaths.Contains(original.Source.Path));

        var reader = new RelationalRowValues(store, table, original);
        GraphAdjacencyRowEncoding.AddOriginalHeader(values, false, null, null, decoder, reader);
        GraphAdjacencyRowEncoding.AddOriginalWitness(values, decoder, reader);
    }

    private static async ValueTask<Endpoints> EndpointsAsync(
        GraphRelationalMutationStore store,
        GraphRelationalMutationRow original,
        CancellationToken cancellationToken
    )
    {
        await GraphRelationalMutationRows
            .CaptureKeysAsync(store, original, cancellationToken)
            .ConfigureAwait(false);

        var source = original.Source;
        var first = await store
            .ReadKeyAsync(original, source.SourceKey!, cancellationToken)
            .ConfigureAwait(false);

        var second = await store
            .ReadKeyAsync(original, source.TargetKey!, cancellationToken)
            .ConfigureAwait(false);

        GraphRelationalMutationRow? from = null;
        GraphRelationalMutationRow? to = null;

        try
        {
            from = await FindNodeAsync(store, first, cancellationToken)
                    .ConfigureAwait(false)
                ?? throw Invalid("An original endpoint is outside the participating node population.");

            to = await FindNodeAsync(store, second, cancellationToken)
                    .ConfigureAwait(false)
                ?? throw Invalid("An original endpoint is outside the participating node population.");

            await GraphRelationalMutationRows
                .CaptureKeysAsync(store, from, cancellationToken)
                .ConfigureAwait(false);

            await GraphRelationalMutationRows
                .CaptureKeysAsync(store, to, cancellationToken)
                .ConfigureAwait(false);

            var kind = await GraphRelationalMutationRows
                .KindAsync(store, original, cancellationToken)
                .ConfigureAwait(false);

            var self = await GraphRelationalMutationRows
                .KeyMatchesAsync(store, to, to.Source.Key!, first, cancellationToken)
                .ConfigureAwait(false);

            var arcs = GraphArcSet.Create(store.Binding.Descriptor.Rules, kind, self);
            await RequireLogicalOwnerAsync(store, original, first, second, kind, cancellationToken)
                .ConfigureAwait(false);

            return new Endpoints(from, to, kind, arcs);
        }
        catch
        {
            from?.Dispose();
            to?.Dispose();

            throw;
        }
    }

    internal static ValueTask<GraphRelationalMutationRow?> FindParticipatingNodeAsync(
        GraphRelationalMutationStore store,
        GraphSourceKey key,
        CancellationToken cancellationToken
    ) => FindNodeAsync(store, key, cancellationToken);

    private static async ValueTask<GraphRelationalMutationRow?> FindNodeAsync(
        GraphRelationalMutationStore store,
        GraphSourceKey key,
        CancellationToken cancellationToken
    )
    {
        GraphRelationalMutationRow? found = null;

        try
        {
            var sources = store.Binding.Descriptor.Sources;

            // WHY: Keep ordered index access to resolve a canonical node in the existing node-source order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < sources.Count; index++)
            {
                var source = sources[index];

                if (source.Kind is not (GraphSourceKind.Node or GraphSourceKind.HostNode))
                {
                    continue;
                }

                await foreach (var row in store
                    .ReadRowsAsync(
                        source,
                        source.Key,
                        key,
                        null,
                        cancellationToken,
                        maximumRows: 2)

                    // WHY: ReadRowsAsync already receives the same token;
                    // keep the enumeration cancellation contract explicit.
                    // ReSharper disable once RedundantWithCancellation
                    .WithCancellation(cancellationToken)
                    .ConfigureAwait(false))
                {
                    if (found is null)
                    {
                        found = row;

                        continue;
                    }

                    using (row)
                    {
                        if (!await GraphRelationalMutationRows
                            .SamePhysicalAsync(store, found, row, cancellationToken)
                            .ConfigureAwait(false))
                        {
                            throw Invalid("A canonical node resolves to multiple physical population owners.");
                        }
                    }
                }
            }

            return found;
        }
        catch
        {
            found?.Dispose();

            throw;
        }
    }

    private static async ValueTask RequireLogicalOwnerAsync(
        GraphRelationalMutationStore store,
        GraphRelationalMutationRow original,
        GraphSourceKey first,
        GraphSourceKey second,
        EdgeKind kind,
        CancellationToken cancellationToken
    )
    {
        var named = store.Binding.Descriptor.IsMultigraph;
        var key = named
            ? await store
                .ReadKeyAsync(original, original.Source.Key!, cancellationToken)
                .ConfigureAwait(false)
            : null;

        var sources = store.Binding.Descriptor.Sources;
        var claim = new LogicalClaim(first, second, key, kind);

        // WHY: Keep ordered index access to resolve logical owners in the existing edge-source order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < sources.Count; index++)
        {
            var source = sources[index];

            if (source.Kind is not GraphSourceKind.Edge)
            {
                continue;
            }

            await RequireSourceClaimAsync(store, original, source, claim, cancellationToken)
                .ConfigureAwait(false);

            if (!named
                && kind is EdgeKind.Undirected)
            {
                await RequireSourceClaimAsync(
                        store,
                        original,
                        source,
                        claim with
                        {
                            First = second,
                            Second = first,
                        },
                        cancellationToken)
                    .ConfigureAwait(false);
            }
        }
    }

    private static async ValueTask RequireSourceClaimAsync(
        GraphRelationalMutationStore store,
        GraphRelationalMutationRow original,
        GraphSourceDescriptor source,
        LogicalClaim claim,
        CancellationToken cancellationToken
    )
    {
        var named = store.Binding.Descriptor.IsMultigraph;
        var values = named
            ? null
            : await GraphRelationalMutationRows
                .StructureAsync(
                    store,
                    source,
                    store.GraphKey,
                    null,
                    claim.First,
                    claim.Second,
                    claim.Kind,
                    cancellationToken)
                .ConfigureAwait(false);

        if (!named
            && values is null)
        {
            return;
        }

        await foreach (var row in store
            .ReadRowsAsync(
                source,
                named
                    ? source.Key
                    : null,
                claim.Key,
                values,
                cancellationToken,
                maximumRows: 2)

            // WHY: ReadRowsAsync already receives the same token;
            // keep the enumeration cancellation contract explicit.
            // ReSharper disable once RedundantWithCancellation
            .WithCancellation(cancellationToken)
            .ConfigureAwait(false))
        {
            using (row)
            {
                if (!await GraphRelationalMutationRows
                    .SamePhysicalAsync(store, original, row, cancellationToken)
                    .ConfigureAwait(false))
                {
                    throw Invalid("One logical edge resolves to multiple independent physical originals.");
                }
            }
        }
    }

    private readonly struct RelationalContributionRows : IGraphAdjacencyContributionRows
    {
        private readonly GraphRelationalMutationStore _store;
        private readonly ulong _generation;
        private readonly GraphRelationalMutationRow _original;
        private readonly Endpoints _endpoints;

        public RelationalContributionRows(
            GraphRelationalMutationStore store,
            ulong generation,
            GraphRelationalMutationRow original,
            Endpoints endpoints
        )
        {
            _store = store;
            _generation = generation;
            _original = original;
            _endpoints = endpoints;
        }

        public int OrientationCount => _endpoints.Arcs.Count;

        public async ValueTask<bool> ReadOwnerAsync(
            GraphAdjacencyOriginalReferences references,
            CancellationToken cancellationToken
        )
        {
            if (!_store.Binding.Descriptor.IsMultigraph)
            {
                return true;
            }

            var owner = Table(_store, GraphAdjacencyTableRole.MultiOwner);
            var values = OriginalValues(_store, owner, _generation, _original, references.Original);
            values.Add(Property(owner, "Kind"), (byte)_endpoints.Kind);
            using var row = await FindAsync(
                    _store,
                    owner,
                    OwnerIdentity(_store, owner, _generation, _original, references.Original),
                    cancellationToken)
                .ConfigureAwait(false);

            return row is not null
                && await _store
                    .MatchAsync(row, values, cancellationToken)
                    .ConfigureAwait(false);
        }

        public async ValueTask<GraphAdjacencyContributionEvidence> ReadOrientationsAsync(
            GraphAdjacencyOriginalReferences references,
            CancellationToken cancellationToken
        )
        {
            var arc = Table(
                _store,
                _store.Binding.Descriptor.IsMultigraph
                    ? GraphAdjacencyTableRole.MultiArc
                    : GraphAdjacencyTableRole.SimpleArc);

            var identity = OwnerIdentity(_store, arc, _generation, _original, references.Original);
            var evidence = new GraphAdjacencyContributionEvidence(true, 0, 0);

            await foreach (var stored in _store
                .ReadRowsAsync(arc, null, null, identity, cancellationToken)

                // WHY: ReadRowsAsync already receives the same token;
                // keep the enumeration cancellation contract explicit.
                // ReSharper disable once RedundantWithCancellation
                .WithCancellation(cancellationToken)
                .ConfigureAwait(false))
            {
                using (stored)
                {
                    if (stored.Value(Property(arc, "Orientation")) is not byte orientation)
                    {
                        throw Invalid("A retained original has an invalid orientation representation.");
                    }

                    GraphAdjacencyMaintenance.RequireOrientationOrdinal(orientation, OrientationCount);
                    var matches = await _store
                        .MatchAsync(
                            stored,
                            ArcValues(
                                _store,
                                arc,
                                _generation,
                                _original,
                                references.Original,
                                _endpoints,
                                references.FromNode,
                                references.ToNode,
                                orientation),
                            cancellationToken)
                        .ConfigureAwait(false);

                    evidence = GraphAdjacencyMaintenance.ObserveOrientation(
                        evidence,
                        orientation,
                        OrientationCount,
                        matches);
                }
            }

            return evidence;
        }
    }

    // WHY: The bounded value aggregate avoids a captured asynchronous closure for every original/source pair.
    private readonly record struct LogicalClaim(
        GraphSourceKey First,
        GraphSourceKey Second,
        GraphSourceKey? Key,
        EdgeKind Kind
    );

    private sealed class Endpoints : IDisposable
    {
        public Endpoints(
            GraphRelationalMutationRow from,
            GraphRelationalMutationRow to,
            EdgeKind kind,
            GraphArcSet arcs
        )
        {
            From = from;
            To = to;
            Kind = kind;
            Arcs = arcs;
        }

        internal GraphRelationalMutationRow From { get; }
        internal GraphRelationalMutationRow To { get; }
        internal EdgeKind Kind { get; }
        internal GraphArcSet Arcs { get; }

        public void Dispose()
        {
            From.Dispose();
            To.Dispose();
        }
    }
}
