namespace Doka.EntityFrameworkCore.Graph.MySql;

internal static partial class MySqlGraphAdjacencyStore
{
    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    private readonly record struct NativeOriginalAddress(
        ulong? Original,
        Dictionary<IProperty, object?> Owner,
        Dictionary<IProperty, object?> Arcs
    );

    /// <summary>Binds native addresses and returns effects without owning withdrawal policy.</summary>
    private readonly struct NativeWithdrawalRows : IGraphAdjacencyWithdrawalRows<NativeOriginalAddress>
    {
        private readonly MySqlGraphWriteProtection _protection;
        private readonly ulong _generation;
        private readonly MySqlGraphWriteProtection.ProtectedRow _captured;
        private readonly (EdgeKind Kind, GraphArcSet Arcs) _shape;

        public NativeWithdrawalRows(
            MySqlGraphWriteProtection protection,
            ulong generation,
            MySqlGraphWriteProtection.ProtectedRow captured,
            (EdgeKind Kind, GraphArcSet Arcs) shape = default
        )
        {
            _protection = protection;
            _generation = generation;
            _captured = captured;
            _shape = shape;
        }

        public bool IsMultigraph => _protection.Descriptor.IsMultigraph;

        public Exception Failure(
            string message
        ) => Invariant(message);

        private MySqlGraphMutationTable Arc => _protection.Table(
            IsMultigraph
                ? GraphAdjacencyTableRole.MultiArc
                : GraphAdjacencyTableRole.SimpleArc);

        private MySqlGraphMutationTable Owner => IsMultigraph
            ? _protection.Table(GraphAdjacencyTableRole.MultiOwner)
            : Arc;

        public async ValueTask<GraphAdjacencyWithdrawal<NativeOriginalAddress>> ReadAddressAsync(
            bool retiring,
            CancellationToken cancellationToken
        )
        {
            var compact = Has(_protection.Descriptor.Adjacency!, GraphAdjacencyTableRole.CompactOriginal);
            ulong? original = null;

            if (compact)
            {
                original = retiring
                    ? await MySqlGraphCompactReferences
                        .FindRetiringOriginalAsync(
                            _protection,
                            _generation,
                            _captured,
                            cancellationToken)
                        .ConfigureAwait(false)
                    : await MySqlGraphCompactReferences
                        .FindBeforeOriginalAsync(
                            _protection,
                            _generation,
                            _captured,
                            cancellationToken)
                        .ConfigureAwait(false);
            }

            if (compact && original is null)
            {
                return default;
            }

            var owner = OriginalValues(
                _protection,
                Owner,
                _generation,
                _captured.Source,
                _captured.Root,
                _captured.Values,
                original);

            var arcs = owner;

            if (IsMultigraph)
            {
                arcs = Scope(_protection, Arc, _generation);
                Logical(arcs, Arc, _captured.Source, _captured.Root, _captured.Values);
            }

            return new GraphAdjacencyWithdrawal<NativeOriginalAddress>(
                true,
                new NativeOriginalAddress(original, owner, arcs));
        }

        public ValueTask<bool> OwnerExistsAsync(
            NativeOriginalAddress state,
            CancellationToken cancellationToken
        ) => ExistsAsync(_protection, Owner, state.Owner, cancellationToken);

        public async ValueTask<GraphAdjacencyContributionProof> ReadOrientationsAsync(
            NativeOriginalAddress state,
            CancellationToken cancellationToken
        )
        {
            var evidence = await ReadOrientationEvidenceAsync(
                    _protection,
                    Arc,
                    state.Arcs,
                    _captured.Source,
                    _captured.Root,
                    _captured.Values,
                    _shape.Kind,
                    _shape.Arcs,
                    cancellationToken)
                .ConfigureAwait(false);

            return new GraphAdjacencyContributionProof(_shape.Arcs.Count, evidence);
        }

        public async ValueTask<GraphAdjacencyDeleteEvidence> DeleteAsync(
            NativeOriginalAddress state,
            GraphAdjacencyTableRole role,
            bool observeAbsence,
            CancellationToken cancellationToken
        )
        {
            var table = _protection.Table(role);
            var address = Address(state, role);
            var removed = await table
                .DeleteAsync(_protection, address, cancellationToken)
                .ConfigureAwait(false);

            var proof = GraphAdjacencyEffectProof.ExactProtectedStatement;

            if (observeAbsence)
            {
                proof = await ExistsAsync(_protection, table, address, cancellationToken)
                    .ConfigureAwait(false)
                    ? GraphAdjacencyEffectProof.Unproven
                    : GraphAdjacencyEffectProof.Readback;
            }

            return new GraphAdjacencyDeleteEvidence(removed, proof);
        }

        public bool HasOriginalMap(
            NativeOriginalAddress state
        ) => state.Original is not null;

        public ValueTask<bool> MapReferencedAsync(
            NativeOriginalAddress state,
            CancellationToken cancellationToken
        )
        {
            var identity = Scope(_protection, Owner, _generation);
            identity.Add(Owner.Property("Original"), state.Original!.Value);

            return ExistsAsync(_protection, Owner, identity, cancellationToken);
        }

        // WHY: Mapped values carry the CLR types of their EF Core properties, which differ within one map; EF Core and
        // ADO.NET exchange them as object.
        private Dictionary<IProperty, object?> Address(
            NativeOriginalAddress state,
            GraphAdjacencyTableRole role
        )
        {
            if (role is not GraphAdjacencyTableRole.CompactOriginal)
            {
                return role is GraphAdjacencyTableRole.MultiOwner
                    ? state.Owner
                    : state.Arcs;
            }

            var map = _protection.Table(role);
            var identity = Scope(_protection, map, _generation);
            identity.Add(map.Property("Original"), state.Original!.Value);

            return identity;
        }
    }
}
