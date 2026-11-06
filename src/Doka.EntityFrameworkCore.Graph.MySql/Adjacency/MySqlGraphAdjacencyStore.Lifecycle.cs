namespace Doka.EntityFrameworkCore.Graph.MySql;

internal static partial class MySqlGraphAdjacencyStore
{
    /// <summary>Admits an isolated actual node to every retained compact-node population.</summary>
    internal static async ValueTask PutLifecycleNodeAsync(
        MySqlGraphWriteProtection protection,
        MySqlGraphWriteProtection.ProtectedRow node,
        CancellationToken cancellationToken,
        bool inserted = false,
        MySqlGraphWriteProtection.LifecycleEvidence.NodeAbsence? absence = null,
        MySqlGraphWriteProtection.LifecycleEvidence.NodeSourceBaseline? baseline = null
    )
    {
        protection.Validate();

        if (protection.Descriptor.Adjacency is not { } adjacency
            || !Has(adjacency, GraphAdjacencyTableRole.CompactNode))
        {
            return;
        }

        var birth = inserted
            ? await protection
                .Lifecycle
                .RequireBirthAsync(node, cancellationToken, absence, baseline)
                .ConfigureAwait(false)
            : null;

        for (var index = 0; index < protection.GenerationState.Generations.Count; index++)
        {
            _ = birth is not null
                ? await MySqlGraphCompactReferences
                    .ResolveLifecycleNodeAsync(
                        birth,
                        protection.GenerationState.Generations[index],
                        cancellationToken)
                    .ConfigureAwait(false)
                : await MySqlGraphCompactReferences
                    .ResolveNodeAsync(
                        protection,
                        protection.GenerationState.Generations[index],
                        node.Source,
                        node.Root,
                        node.Values,
                        cancellationToken)
                    .ConfigureAwait(false);
        }
    }

    /// <summary>Withdraws the actual compact node only after explicit incident originals were removed.</summary>
    internal static async ValueTask RemoveLifecycleNodeAsync(
        MySqlGraphWriteProtection protection,
        MySqlGraphWriteProtection.ProtectedRow node,
        CancellationToken cancellationToken
    )
    {
        protection.Validate();

        if (protection.Descriptor.Adjacency is not { } adjacency)
        {
            return;
        }

        if (!Has(adjacency, GraphAdjacencyTableRole.CompactNode))
        {
            await WithdrawRetiringNodeAsync(protection, node, cancellationToken)
                .ConfigureAwait(false);

            return;
        }

        var table = protection.Table(GraphAdjacencyTableRole.CompactNode);

        for (var index = 0; index < protection.GenerationState.Generations.Count; index++)
        {
            var generation = protection.GenerationState.Generations[index];
            var reference = await MySqlGraphCompactReferences
                .FindBeforeNodeAsync(
                    protection,
                    generation,
                    node,
                    cancellationToken)
                .ConfigureAwait(false);

            if (reference is null
                && protection.GenerationState.IsPartialOnlineGeneration(generation))
            {
                continue;
            }

            if (reference is null)
            {
                throw Invariant("Validated adjacency coverage lost an isolated participating node.");
            }

            var identity = Scope(protection, table, generation);
            identity.Add(table.Property("Node"), reference.Value);

            if (await table
                    .DeleteAsync(protection, identity, cancellationToken)
                    .ConfigureAwait(false)
                != 1
                || await ExistsAsync(protection, table, identity, cancellationToken)
                    .ConfigureAwait(false))
            {
                throw Invariant("The actual isolated compact node did not withdraw exactly once.");
            }
        }

        await WithdrawRetiringNodeAsync(protection, node, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>Retires derived instance storage after actual original, node and owner retirement.</summary>
    internal static async ValueTask EndLifecycleAsync(
        MySqlGraphWriteProtection protection,
        CancellationToken cancellationToken
    )
    {
        protection.Validate();

        if (protection.Descriptor.Adjacency is not { } adjacency)
        {
            return;
        }

        await protection
            .RequireLifecycleInstanceAbsentAsync(cancellationToken)
            .ConfigureAwait(false);

        await GraphAdjacencyMaintenance
            .RetireAsync(
                new NativeRetirementRows(protection, null),
                GraphAdjacencyRetirementScope.Instance,
                cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>Clears only derived rows after the rebuild owner qualified the exact generation.</summary>
    internal static ValueTask ClearGenerationRowsAsync(
        MySqlGraphWriteProtection protection,
        ulong generation,
        CancellationToken token
    ) => GraphAdjacencyMaintenance.RetireAsync(
        new NativeRetirementRows(protection, generation),
        GraphAdjacencyRetirementScope.DerivedRows,
        token);

    /// <summary>Withdraws a nonactive target through the same dependency-ordered retirement protocol.</summary>
    internal static ValueTask RetireGenerationAsync(
        MySqlGraphWriteProtection protection,
        ulong generation,
        CancellationToken token
    ) => GraphAdjacencyMaintenance.RetireAsync(
        new NativeRetirementRows(protection, generation),
        GraphAdjacencyRetirementScope.Generation,
        token);

    /// <summary>Retires addressed native rows while retaining count/readback guarantees at the boundary.</summary>
    private readonly struct NativeRetirementRows : IGraphAdjacencyRetirementRows
    {
        private readonly MySqlGraphWriteProtection _protection;
        private readonly ulong? _generation;

        public NativeRetirementRows(
            MySqlGraphWriteProtection protection,
            ulong? generation
        )
        {
            _protection = protection;
            _generation = generation;
        }

        /// <inheritdoc />
        public bool HasRole(
            GraphAdjacencyTableRole role
        ) => Has(_protection.Descriptor.Adjacency!, role);

        /// <inheritdoc />
        public async ValueTask<GraphAdjacencyFenceEvidence> WithdrawScopeFencesAsync(
            CancellationToken token
        )
        {
            var header = _protection.Table(GraphAdjacencyTableRole.Scope);
            var scope = _protection.ScopeValues(header);
            var fences = GraphAdjacencyMaintenance.ScopeFences(
                new MySqlGraphAdjacencyColumns(header),
                _protection.Descriptor.Adjacency!.Declaration.OnlineRebuild);

            var cleared = new Dictionary<IProperty, object?>(scope);

            foreach (var pair in fences)
            {
                cleared.Add(pair.Key, pair.Value);
            }

            var changed = await header
                .UpdateAsync(_protection, scope, fences, token)
                .ConfigureAwait(false);

            var matches = changed == 1
                && await ExistsAsync(_protection, header, cleared, token)
                    .ConfigureAwait(false);

            return new GraphAdjacencyFenceEvidence(
                true,
                changed,
                matches
                    ? GraphAdjacencyEffectProof.Readback
                    : GraphAdjacencyEffectProof.Unproven);
        }

        /// <inheritdoc />

        // WHY: This branch refuses the optional bulk shortcut without work; token-aware role retirement follows.
        public ValueTask<bool> TryClearDerivedRowsAsync(
            CancellationToken token
        ) => ValueTask.FromResult(false);

        /// <inheritdoc />
        public async ValueTask<GraphAdjacencyDeleteEvidence> DeleteRoleAsync(
            GraphAdjacencyTableRole role,
            bool observeAbsence,
            CancellationToken token
        )
        {
            var table = _protection.Table(role);
            var address = _protection.ScopeValues(table);

            if (_generation is { } number)
            {
                address.Add(table.Property("Generation"), number);
            }

            var removed = await table
                .DeleteAsync(_protection, address, token)
                .ConfigureAwait(false);

            var proof = GraphAdjacencyEffectProof.ExactProtectedStatement;

            if (observeAbsence)
            {
                proof = await ExistsAsync(_protection, table, address, token)
                    .ConfigureAwait(false)
                    ? GraphAdjacencyEffectProof.Unproven
                    : GraphAdjacencyEffectProof.Readback;
            }

            return new GraphAdjacencyDeleteEvidence(removed, proof);
        }

        public Exception Failure(
            string message
        ) => Invariant(message);
    }
}
