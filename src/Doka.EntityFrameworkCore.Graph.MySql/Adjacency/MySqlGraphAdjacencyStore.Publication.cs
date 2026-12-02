namespace Doka.EntityFrameworkCore.Graph.MySql;

internal static partial class MySqlGraphAdjacencyStore
{
    /// <summary>Supplies native row construction and evidence to the shared publication order.</summary>
    private readonly struct NativePublicationRows : IGraphAdjacencyPublicationRows<int>
    {
        private readonly MySqlGraphWriteProtection _protection;
        private readonly GraphSourceDescriptor _source;

        private readonly MySqlGraphWriterSourceQuery.BoundRoot _root;

        // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
        // ADO.NET exchange them as object.
        private readonly object?[] _row;
        private readonly MySqlGraphWriteProtection.OriginalEndpoints _endpoints;
        private readonly ulong _generation;
        private readonly bool _verify;
        private readonly bool _republish;
        private readonly MySqlGraphWriteProtection.MaintenanceScope? _maintenance;
        private readonly MySqlGraphWriteProtection.CurrentPage? _page;

        // WHY: Column values and key components of one row carry different CLR types; EF Core and ADO.NET exchange them
        // as object.
        public NativePublicationRows(
            MySqlGraphWriteProtection protection,
            GraphSourceDescriptor source,
            MySqlGraphWriterSourceQuery.BoundRoot root,
            object?[] row,
            MySqlGraphWriteProtection.OriginalEndpoints endpoints,
            ulong generation,
            bool verify,
            bool republish,
            MySqlGraphWriteProtection.MaintenanceScope? maintenance = null,
            MySqlGraphWriteProtection.CurrentPage? page = null
        )
        {
            _protection = protection;
            _source = source;
            _root = root;
            _row = row;
            _endpoints = endpoints;
            _generation = generation;
            _verify = verify;
            _republish = republish;
            _maintenance = maintenance;
            _page = page;
        }

        /// <inheritdoc />
        public bool IsMultigraph => _protection.Descriptor.IsMultigraph;

        /// <inheritdoc />
        public int OrientationCount => _endpoints.Arcs.Count;

        public bool HasRole(
            GraphAdjacencyTableRole role
        ) => Has(_protection.Descriptor.Adjacency!, role);

        public GraphAdjacencyPublishedRow ObserveInsertedRow(
            int result
        ) => new(
            result,
            result == 1
                ? GraphAdjacencyEffectProof.ExactProtectedStatement
                : GraphAdjacencyEffectProof.Unproven);

        public ValueTask<ulong> ResolveReferenceAsync(
            GraphAdjacencyTableRole role,
            int endpoint,
            CancellationToken cancellationToken
        )
        {
            if (role is GraphAdjacencyTableRole.CompactOriginal)
            {
                return _page is null
                    ? MySqlGraphCompactReferences.ResolveOriginalAsync(
                        _protection,
                        _generation,
                        _source,
                        _root,
                        _row,
                        cancellationToken,
                        _republish)
                    : MySqlGraphCompactReferences.ResolveRebuildOriginalAsync(
                        _maintenance!,
                        _generation,
                        _page,
                        _row,
                        cancellationToken);
            }

            var node = endpoint == 0
                ? _endpoints.From
                : _endpoints.To;

            return _page is null
                ? NodeAsync(_protection, _generation, node, cancellationToken)
                : MySqlGraphCompactReferences.GetNodeAsync(
                    _protection,
                    _generation,
                    node.Source,
                    node.Root,
                    node.Values,
                    cancellationToken);
        }

        /// <inheritdoc />
        public ValueTask<int> InsertOwnerAsync(
            GraphAdjacencyOriginalReferences references,
            CancellationToken cancellationToken
        )
        {
            var owner = _protection.Table(GraphAdjacencyTableRole.MultiOwner);
            var values = _page is null
                ? OriginalValues(
                    _protection,
                    owner,
                    _generation,
                    _source,
                    _root,
                    _row,
                    references.Original)
                : OriginalHeaderValues(
                    _protection,
                    owner,
                    _generation,
                    _source,
                    _root,
                    _row,
                    references.Original);

            values.Add(owner.Property("Kind"), (byte)_endpoints.Kind);

            if (_page is not null
                && references.Original is null)
            {
                return owner.InsertRebuildOriginalAsync(
                    _maintenance!,
                    _generation,
                    _page,
                    _row,
                    values,
                    cancellationToken);
            }

            // WHY: This physical insertion already returns a bounded native effect count.
            // Forward its ValueTask directly instead of allocating an asynchronous conversion wrapper.
            return owner.InsertAsync(_protection, values, cancellationToken);
        }

        /// <inheritdoc />
        public ValueTask<int> InsertOrientationAsync(
            GraphAdjacencyOriginalReferences references,
            int orientation,
            CancellationToken cancellationToken
        )
        {
            var arc = _protection.Table(
                IsMultigraph
                    ? GraphAdjacencyTableRole.MultiArc
                    : GraphAdjacencyTableRole.SimpleArc);

            var values = ArcValues(
                _protection,
                arc,
                _generation,
                _source,
                _root,
                _row,
                _endpoints,
                references.Original,
                references.FromNode,
                references.ToNode,
                orientation,
                _page);

            if (_page is not null
                && !IsMultigraph
                && references.Original is null)
            {
                return arc.InsertRebuildOriginalAsync(
                    _maintenance!,
                    _generation,
                    _page,
                    _row,
                    values,
                    cancellationToken);
            }

            return arc.InsertAsync(_protection, values, cancellationToken);
        }

        /// <inheritdoc />
        public ValueTask<GraphAdjacencyContributionEvidence> ReadContributionAsync(
            GraphAdjacencyOriginalReferences references,
            GraphAdjacencyContributionEvidence published,
            CancellationToken cancellationToken
        )
        {
            if (!_verify
                && GraphAdjacencyMaintenance.IsCompleteContribution(published, OrientationCount))
            {
                return ValueTask.FromResult(published);
            }

            return _page is null
                ? GraphAdjacencyMaintenance.ReadContributionAsync(
                    new NativeContributionRows(
                        _protection,
                        _generation,
                        _source,
                        _root,
                        _row,
                        _endpoints.Kind,
                        _endpoints.Arcs),
                    references,
                    cancellationToken)
                : ReadCurrentContributionAsync(
                    _maintenance!,
                    _generation,
                    _page,
                    _row,
                    _endpoints.Arcs,
                    cancellationToken);
        }
    }

    /// <summary>Returns native owner and set-relation evidence; shared code accepts the complete
    /// contribution.</summary>
    private readonly struct NativeContributionRows : IGraphAdjacencyContributionRows
    {
        private readonly MySqlGraphWriteProtection _protection;
        private readonly ulong _generation;
        private readonly GraphSourceDescriptor _source;

        private readonly MySqlGraphWriterSourceQuery.BoundRoot _root;

        // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
        // ADO.NET exchange them as object.
        private readonly object?[] _row;
        private readonly EdgeKind _kind;
        private readonly GraphArcSet _arcs;

        // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
        // ADO.NET exchange them as object.
        public NativeContributionRows(
            MySqlGraphWriteProtection protection,
            ulong generation,
            GraphSourceDescriptor source,
            MySqlGraphWriterSourceQuery.BoundRoot root,
            object?[] row,
            EdgeKind kind,
            GraphArcSet arcs
        )
        {
            _protection = protection;
            _generation = generation;
            _source = source;
            _root = root;
            _row = row;
            _kind = kind;
            _arcs = arcs;
        }

        public int OrientationCount => _arcs.Count;

        private MySqlGraphMutationTable Arc => _protection.Table(
            _protection.Descriptor.IsMultigraph
                ? GraphAdjacencyTableRole.MultiArc
                : GraphAdjacencyTableRole.SimpleArc);

        public ValueTask<bool> ReadOwnerAsync(
            GraphAdjacencyOriginalReferences references,
            CancellationToken cancellationToken
        )
        {
            var owner = _protection.Descriptor.IsMultigraph
                ? _protection.Table(GraphAdjacencyTableRole.MultiOwner)
                : Arc;

            var values = OriginalValues(
                _protection,
                owner,
                _generation,
                _source,
                _root,
                _row,
                references.Original);

            values.Add(owner.Property("Kind"), (byte)_kind);

            return ExistsAsync(_protection, owner, values, cancellationToken);
        }

        public ValueTask<GraphAdjacencyContributionEvidence> ReadOrientationsAsync(
            GraphAdjacencyOriginalReferences references,
            CancellationToken cancellationToken
        )
        {
            var identity = _protection.Descriptor.IsMultigraph
                ? Scope(_protection, Arc, _generation)
                : OriginalValues(
                    _protection,
                    Arc,
                    _generation,
                    _source,
                    _root,
                    _row,
                    references.Original);

            if (_protection.Descriptor.IsMultigraph)
            {
                Logical(identity, Arc, _source, _root, _row);
            }
            else
            {
                identity.Add(Arc.Property("Kind"), (byte)_kind);
            }

            return ReadOrientationEvidenceAsync(
                _protection,
                Arc,
                identity,
                _source,
                _root,
                _row,
                _kind,
                _arcs,
                cancellationToken);
        }
    }
}
