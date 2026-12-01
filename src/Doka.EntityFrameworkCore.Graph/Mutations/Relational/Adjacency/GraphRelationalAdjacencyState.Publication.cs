namespace Doka.EntityFrameworkCore.Graph;

internal static partial class GraphRelationalAdjacencyState
{
    /// <summary>Supplies relational row IO to the provider-independent original publication order.</summary>
    private readonly struct RelationalPublicationRows
        : IGraphAdjacencyPublicationRows<GraphAdjacencyPublishedRow>
    {
        private readonly GraphRelationalMutationStore _store;
        private readonly ulong _generation;
        private readonly GraphRelationalMutationRow _original;
        private readonly Endpoints _endpoints;
        private readonly bool _createMissingNodes;
        private readonly bool _allocateOriginal;

        public RelationalPublicationRows(
            GraphRelationalMutationStore store,
            ulong generation,
            GraphRelationalMutationRow original,
            Endpoints endpoints,
            bool createMissingNodes,
            bool allocateOriginal = true
        )
        {
            _store = store;
            _generation = generation;
            _original = original;
            _endpoints = endpoints;
            _createMissingNodes = createMissingNodes;
            _allocateOriginal = allocateOriginal;
        }

        /// <inheritdoc />
        public bool IsMultigraph => _store.Binding.Descriptor.IsMultigraph;

        /// <inheritdoc />
        public int OrientationCount => _endpoints.Arcs.Count;

        public bool HasRole(
            GraphAdjacencyTableRole role
        ) => Has(_store, role);

        public GraphAdjacencyPublishedRow ObserveInsertedRow(
            GraphAdjacencyPublishedRow result
        ) => result;

        public ValueTask<ulong> ResolveReferenceAsync(
            GraphAdjacencyTableRole role,
            int endpoint,
            CancellationToken cancellationToken
        ) => role is GraphAdjacencyTableRole.CompactOriginal
            ? OriginalAsync(_store, _generation, _original, _allocateOriginal, cancellationToken)
            : NodeAsync(
                _store,
                _generation,
                endpoint == 0
                    ? _endpoints.From
                    : _endpoints.To,
                _createMissingNodes,
                cancellationToken);

        /// <inheritdoc />
        public ValueTask<GraphAdjacencyPublishedRow> InsertOwnerAsync(
            GraphAdjacencyOriginalReferences references,
            CancellationToken cancellationToken
        )
        {
            var owner = Table(_store, GraphAdjacencyTableRole.MultiOwner);
            var values = OriginalValues(_store, owner, _generation, _original, references.Original);
            values.Add(Property(owner, "Kind"), (byte)_endpoints.Kind);

            return PutExactAsync(
                _store,
                owner,
                OwnerIdentity(
                    _store,
                    owner,
                    _generation,
                    _original,
                    references.Original),
                values,
                cancellationToken);
        }

        /// <inheritdoc />
        public ValueTask<GraphAdjacencyPublishedRow> InsertOrientationAsync(
            GraphAdjacencyOriginalReferences references,
            int orientation,
            CancellationToken cancellationToken
        )
        {
            var arc = Table(
                _store,
                IsMultigraph
                    ? GraphAdjacencyTableRole.MultiArc
                    : GraphAdjacencyTableRole.SimpleArc);

            var values = ArcValues(
                _store,
                arc,
                _generation,
                _original,
                references.Original,
                _endpoints,
                references.FromNode,
                references.ToNode,
                orientation);

            var identity = OwnerIdentity(_store, arc, _generation, _original, references.Original);
            identity.Add(Property(arc, "Orientation"), (byte)orientation);

            return PutExactAsync(_store, arc, identity, values, cancellationToken);
        }

        public ValueTask<GraphAdjacencyContributionEvidence> ReadContributionAsync(
            GraphAdjacencyOriginalReferences references,
            GraphAdjacencyContributionEvidence published,
            CancellationToken cancellationToken
        ) => ValueTask.FromResult(published);
    }

    // WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls):
    // a synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
    // allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
    /// <summary>Returns scoped portable effects and native witness facts to the shared policy.</summary>
    private readonly struct RelationalWithdrawalRows : IGraphAdjacencyWithdrawalRows<ulong?>
    {
        private readonly GraphRelationalMutationStore _store;
        private readonly ulong _generation;
        private readonly GraphRelationalMutationRow _original;

        public RelationalWithdrawalRows(
            GraphRelationalMutationStore store,
            ulong generation,
            GraphRelationalMutationRow original
        )
        {
            _store = store;
            _generation = generation;
            _original = original;
        }

        public bool IsMultigraph => _store.Binding.Descriptor.IsMultigraph;

        public Exception Failure(
            string message
        ) => Invalid(message);

        public async ValueTask<GraphAdjacencyWithdrawal<ulong?>> ReadAddressAsync(
            bool retiring,
            CancellationToken cancellationToken
        )
        {
            var mapped = Has(_store, GraphAdjacencyTableRole.CompactOriginal);
            var compact = mapped
                ? await FindOriginalAsync(_store, _generation, _original, cancellationToken)
                    .ConfigureAwait(false)
                : null;

            return new GraphAdjacencyWithdrawal<ulong?>(!mapped || compact is not null, compact);
        }

        public ValueTask<bool> OwnerExistsAsync(
            ulong? compact,
            CancellationToken cancellationToken
        ) => ExistsAsync(
            compact,
            IsMultigraph
                ? GraphAdjacencyTableRole.MultiOwner
                : GraphAdjacencyTableRole.SimpleArc,
            cancellationToken);

        public async ValueTask<GraphAdjacencyContributionProof> ReadOrientationsAsync(
            ulong? compact,
            CancellationToken cancellationToken
        )
        {
            using var endpoints = await EndpointsAsync(_store, _original, cancellationToken)
                .ConfigureAwait(false);

            var references = await GraphAdjacencyMaintenance
                .ResolveReferencesAsync(
                    new RelationalPublicationRows(_store, _generation, _original, endpoints, false, false),
                    cancellationToken)
                .ConfigureAwait(false);

            var evidence = await new RelationalContributionRows(_store, _generation, _original, endpoints)
                .ReadOrientationsAsync(references, cancellationToken)
                .ConfigureAwait(false);

            return new GraphAdjacencyContributionProof(endpoints.Arcs.Count, evidence);
        }

        public async ValueTask<GraphAdjacencyDeleteEvidence> DeleteAsync(
            ulong? compact,
            GraphAdjacencyTableRole role,
            bool observeAbsence,
            CancellationToken cancellationToken
        )
        {
            var removed = await DeleteRowsAsync(_store, Table(_store, role), Address(compact, role), cancellationToken)
                .ConfigureAwait(false);

            return new GraphAdjacencyDeleteEvidence(removed, GraphAdjacencyEffectProof.ExhaustedProtectedRows);
        }

        private async ValueTask<bool> ExistsAsync(
            ulong? compact,
            GraphAdjacencyTableRole role,
            CancellationToken cancellationToken
        )
        {
            var table = Table(_store, role);
            using var found = await FindAsync(_store, table, Address(compact, role), cancellationToken)
                .ConfigureAwait(false);

            return found is not null;
        }

        public bool HasOriginalMap(
            ulong? compact
        ) => compact is not null;

        public async ValueTask<bool> MapReferencedAsync(
            ulong? compact,
            CancellationToken cancellationToken
        )
        {
            var table = Table(
                _store,
                IsMultigraph
                    ? GraphAdjacencyTableRole.MultiOwner
                    : GraphAdjacencyTableRole.SimpleArc);

            var identity = Scope(_store, table, _generation);
            identity.Add(Property(table, "Original"), compact!.Value);
            using var found = await FindAsync(_store, table, identity, cancellationToken)
                .ConfigureAwait(false);

            return found is not null;
        }

        // WHY: Mapped values carry the CLR types of their EF Core properties, which differ within one map; EF Core and
        // ADO.NET exchange them as object.
        private Dictionary<IProperty, object?> Address(
            ulong? compact,
            GraphAdjacencyTableRole role
        )
        {
            var table = Table(_store, role);

            if (role is not GraphAdjacencyTableRole.CompactOriginal)
            {
                return OwnerIdentity(_store, table, _generation, _original, compact);
            }

            var identity = Scope(_store, table, _generation);
            identity.Add(Property(table, "Original"), compact!.Value);

            return identity;
        }
    }
}
