namespace Doka.EntityFrameworkCore.Graph.MySql;

internal static partial class MySqlGraphAdjacencyStore
{
    /// <summary>Withdraws addressed obsolete contributions after strict active before-image validation.</summary>
    private static async ValueTask WithdrawRetiringOriginalAsync(
        MySqlGraphWriteProtection protection,
        MySqlGraphWriteProtection.ProtectedRow captured,
        CancellationToken cancellationToken
    )
    {
        var retired = protection.GenerationState.RetiringOnlineGenerations;

        if (retired.Count == 0)
        {
            return;
        }

        // WHY: WithdrawRetiringOriginalAsync walks retired in stored order, completing each native operation before
        // advancing.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < retired.Count; index++)
        {
            var generation = retired[index];
            protection.GenerationState.RequireRetiringOnlineGeneration(generation);
            await GraphAdjacencyMaintenance
                .WithdrawOriginalAsync<NativeWithdrawalRows,
                    NativeOriginalAddress>(
                    new NativeWithdrawalRows(protection, generation, captured),
                    GraphAdjacencyGenerationParticipation.Retiring,
                    GraphAdjacencyWithdrawalIntent.Retiring,
                    cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <summary>Releases obsolete FK dependencies before a strong node-retirement boundary.</summary>
    internal static async ValueTask WithdrawRetiringNodeAsync(
        MySqlGraphWriteProtection protection,
        MySqlGraphWriteProtection.ProtectedRow node,
        CancellationToken cancellationToken
    )
    {
        var retired = protection.GenerationState.RetiringOnlineGenerations;

        if (retired.Count == 0)
        {
            return;
        }

        var adjacency = protection.Descriptor.Adjacency!;

        // WHY: WithdrawRetiringNodeAsync walks retired in stored order, completing each native operation before
        // advancing.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < retired.Count; index++)
        {
            var generation = retired[index];
            protection.GenerationState.RequireRetiringOnlineGeneration(generation);

            if (Has(adjacency, GraphAdjacencyTableRole.CompactOriginal))
            {
                // WHY: An old owner can survive after all its arcs were removed. A physical
                // node cascade may delete its original principal, so arcs alone cannot find every
                // obsolete RESTRICT dependency. This strong retirement drains only inactive storage.
                await GraphAdjacencyMaintenance
                    .RetireAsync(
                        new NativeRetirementRows(protection, generation),
                        GraphAdjacencyRetirementScope.OriginalDependencies,
                        cancellationToken)
                    .ConfigureAwait(false);
            }

            if (!Has(adjacency, GraphAdjacencyTableRole.CompactNode))
            {
                continue;
            }

            var reference = await MySqlGraphCompactReferences
                .FindRetiringNodeAsync(
                    protection,
                    generation,
                    node,
                    cancellationToken)
                .ConfigureAwait(false);

            if (reference is null)
            {
                continue;
            }

            await GraphAdjacencyMaintenance
                .WithdrawNodeAsync(
                    new NativeRetiringNodeWithdrawal(
                        protection,
                        generation),
                    reference.Value,
                    cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <summary>Supplies addressed retiring-node deletes after its original dependencies were withdrawn.</summary>
    private readonly struct NativeRetiringNodeWithdrawal
        : IGraphAdjacencyNodeWithdrawal
    {
        private readonly MySqlGraphWriteProtection _protection;
        private readonly ulong _generation;

        public NativeRetiringNodeWithdrawal(
            MySqlGraphWriteProtection protection,
            ulong generation
        )
        {
            _protection = protection;
            _generation = generation;
        }

        /// <inheritdoc />
        public async ValueTask RemoveIncidentAsync(
            ulong node,
            string endpoint,
            CancellationToken cancellationToken
        )
        {
            var arc = _protection.Table(
                _protection.Descriptor.IsMultigraph
                    ? GraphAdjacencyTableRole.MultiArc
                    : GraphAdjacencyTableRole.SimpleArc);

            var incident = Scope(_protection, arc, _generation);
            incident.Add(arc.Property(endpoint), node);
            _ = await arc
                .DeleteAsync(_protection, incident, cancellationToken)
                .ConfigureAwait(false);
        }

        /// <inheritdoc />
        public async ValueTask RemoveNodeMapAsync(
            ulong node,
            CancellationToken cancellationToken
        )
        {
            var map = _protection.Table(GraphAdjacencyTableRole.CompactNode);
            var identity = Scope(_protection, map, _generation);
            identity.Add(map.Property("Node"), node);
            _ = await map
                .DeleteAsync(_protection, identity, cancellationToken)
                .ConfigureAwait(false);
        }
    }
}
