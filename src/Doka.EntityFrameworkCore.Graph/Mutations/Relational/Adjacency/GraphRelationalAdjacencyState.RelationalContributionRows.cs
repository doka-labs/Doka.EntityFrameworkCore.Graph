namespace Doka.EntityFrameworkCore.Graph;

internal static partial class GraphRelationalAdjacencyState
{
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
}
