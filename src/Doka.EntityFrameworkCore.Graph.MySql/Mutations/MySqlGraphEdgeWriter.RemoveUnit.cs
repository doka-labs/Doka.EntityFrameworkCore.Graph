namespace Doka.EntityFrameworkCore.Graph.MySql;

internal static partial class MySqlGraphEdgeWriter
{
    private sealed class RemoveUnit<TGraphKey, TNodeKey, TEdgeKey>
        : Unit<TGraphKey, GraphEdgeRemoveReceipt<TGraphKey, TNodeKey, TEdgeKey>>
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        private readonly GraphEdgeRemoveRequest<TGraphKey, TNodeKey, TEdgeKey> _request;

        internal RemoveUnit(
            GraphEdgeRemoveRequest<TGraphKey, TNodeKey, TEdgeKey> request,
            CancellationToken cancellationToken
        ) : base(request.Binding, cancellationToken)
        {
            _request = request;
        }

        private EdgeReference<TGraphKey, TNodeKey, TEdgeKey>? RemovedReference(
            MySqlGraphWriteProtection.ProtectedRow original,
            MySqlGraphWriteProtection.OriginalEndpoints endpoints
        )
        {
            EdgeReference<TGraphKey, TNodeKey, TEdgeKey>? reference = null;
            Exception? failure = null;

            try
            {
                var from = Canonical<TNodeKey>(endpoints.From);
                var to = Canonical<TNodeKey>(endpoints.To);
                var key = Binding.Descriptor.IsMultigraph
                    ? Canonical<TEdgeKey>(original)
                    : GraphRelationalSimpleEdgeIdentity<TNodeKey, TEdgeKey>.Constructor(from, to, endpoints.Kind);

                reference = new EdgeReference<TGraphKey, TNodeKey, TEdgeKey>(
                    OperationBinding.Graph,
                    key,
                    from,
                    to,
                    endpoints.Kind);
            }
            catch (Exception primary)
            {
                failure = primary;
            }

            GraphReadCleanup.Throw(endpoints.Release(failure));

            return reference;
        }

        // WHY: Locator values carry the CLR types of their EF Core properties; EF Core and ADO.NET exchange them as
        // object.
        private (MySqlGraphMutationTable Table, Dictionary<IProperty, object?> Address) DeleteTarget(
            MySqlGraphWriteProtection.ProtectedRow original
        )
        {
            var table = new MySqlGraphMutationTable(
                original.Source.Metadata,
                Binding.Context.GetService<ISqlGenerationHelper>());

            var locator = MySqlGraphSourceQuery.Locator(original.Source);
            var address = new Dictionary<IProperty, object?>(locator.Count);

            // WHY: DeleteTarget appends locator entries directly in their existing traversal order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < locator.Count; index++)
            {
                address.Add(locator[index], original.Value(locator[index]));
            }

            return (table, address);
        }

        // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
        // async helper would allocate that helper's state machine on every suspending call.
        public override async ValueTask<GraphEdgeRemoveReceipt<TGraphKey, TNodeKey, TEdgeKey>> ExecuteAsync(
            MySqlGraphMutationScope scope,
            CancellationToken cancellationToken
        )
        {
            await ReadRuntimeAsync(scope, cancellationToken)
                .ConfigureAwait(false);

            await ProtectSourceClosureAsync(scope, cancellationToken)
                .ConfigureAwait(false);

            Protection = SourceGuard is { } guard
                ? await MySqlGraphWriteProtection
                    .LocalAsync(scope, _request, guard, cancellationToken, OwnProtection)
                    .ConfigureAwait(false)
                : await MySqlGraphWriteProtection
                    .LocalAsync(scope, _request, cancellationToken, OwnProtection)
                    .ConfigureAwait(false);

            await MySqlGraphVersions
                .RequireAsync(
                    scope,
                    Protection,
                    OperationBinding,
                    GraphVersionRole.Edge,
                    _request.KeyCarrier,
                    cancellationToken)
                .ConfigureAwait(false);

            if (Protection.Originals.Count == 0)
            {
                SealSourceBefore();
                await VerifyProofsAsync(null, cancellationToken)
                    .ConfigureAwait(false);

                return new GraphEdgeRemoveReceipt<TGraphKey, TNodeKey, TEdgeKey>(
                    GraphRemoveOutcome.AlreadyAbsent,
                    _request.Key);
            }

            var original = Protection.Originals[0];
            if (_request.HostChange is { } hostChange)
            {
                await WithdrawHostFeaturesAsync(scope, Protection, original, hostChange, cancellationToken)
                    .ConfigureAwait(false);
            }

            var affectedProofs = await RequireAffectedAsync(
                    original.Source,
                    original,
                    static (row, property) => row.Value(property),
                    cancellationToken)
                .ConfigureAwait(false);

            using var ownedFeatures = await MySqlGraphTemporalWritePlan
                .CreateOwnerRemovalAsync(Protection, original, cancellationToken)
                .ConfigureAwait(false);

            List<MySqlGraphNativeProofGuard.Observation> proofs = [.. affectedProofs];
            await ownedFeatures
                .RequireAffectedAsync(
                    async (source, values, operationCancellationToken) => proofs.AddRange(
                        await RequireAffectedAsync(
                                source,
                                values,
                                static (row, property) => row.TryGetValue(property, out var value)
                                    ? value
                                    : throw new GraphQueryException(
                                        GraphQueryFailureReason.UnsupportedCombination,
                                        "A removed feature omitted a required affected proof-domain coordinate."),
                                operationCancellationToken)
                            .ConfigureAwait(false)),
                    operationCancellationToken: cancellationToken)
                .ConfigureAwait(false);

            RequireAtomicEffects(scope);
            EdgeReference<TGraphKey, TNodeKey, TEdgeKey>? removedReference = null;

            if (MySqlGraphMutationGroup.Find(Binding) is { CaptureDirect: true })
            {
                var endpoints = await Protection
                    .ReadOriginalEndpointsAsync(
                        original.Source,
                        original.Root,
                        original.Values,
                        cancellationToken)
                    .ConfigureAwait(false);

                removedReference = RemovedReference(original, endpoints);
            }

            if (Binding.Descriptor.Adjacency is not null)
            {
                await MySqlGraphAdjacencyStore
                    .RemoveOriginalAsync(
                        Protection,
                        original.Source,
                        original.Root,
                        original.Values,
                        cancellationToken)
                    .ConfigureAwait(false);
            }

            await MySqlGraphVersions
                .RetirePrivateAsync(Protection, original, cancellationToken)
                .ConfigureAwait(false);

            var (table, address) = DeleteTarget(original);

            SealSourceBefore();
            await ownedFeatures
                .ApplyAsync(cancellationToken)
                .ConfigureAwait(false);

            var affected = await table
                .DeleteAsync(Protection, address, cancellationToken)
                .ConfigureAwait(false);

            if (affected != 1)
            {
                throw Invalid("Original removal did not affect exactly its protected authoritative row.");
            }

            await RequireDeletedAsync(Protection, table, address, cancellationToken)
                .ConfigureAwait(false);

            await MySqlGraphVersions
                .VerifyMappedInstanceAsync(Protection, cancellationToken)
                .ConfigureAwait(false);

            await VerifyProofsAsync(proofs, cancellationToken)
                .ConfigureAwait(false);

            MySqlGraphMutationGroup.MarkChanged(scope);

            if (removedReference is { } edge)
            {
                await MySqlGraphMutationGroup
                    .Record(
                        scope,
                        new GraphDirectEdgeChange<TGraphKey, TNodeKey, TEdgeKey>(
                            0,
                            GraphDirectEdgeChangeKind.Removed,
                            edge),
                        operationCancellationToken: cancellationToken)
                    .ConfigureAwait(false);
            }

            return new GraphEdgeRemoveReceipt<TGraphKey, TNodeKey, TEdgeKey>(GraphRemoveOutcome.Removed, _request.Key);
        }

        // WHY: Keep Host-only rollback and readback state out of the ordinary edge removal state machine.
        private static async Task WithdrawHostFeaturesAsync(
            MySqlGraphMutationScope scope,
            MySqlGraphWriteProtection protection,
            MySqlGraphWriteProtection.ProtectedRow original,
            Func<CancellationToken, Task> hostChange,
            CancellationToken cancellationToken
        )
        {
            RequireAtomicEffects(scope);
            scope.Boundary.RecordPossibleEffect();
            await MySqlGraphHostSaveCoordinator
                .ExecuteHostCallbackAsync(scope, hostChange, cancellationToken)
                .ConfigureAwait(false);

            using var current = await protection
                    .ReloadOriginalAsync(original, cancellationToken)
                    .ConfigureAwait(false)
                ?? throw Invalid("The Host callback withdrew the protected edge.");

            var properties = original.Root.Properties;

            // WHY: Compare the protected projection in its original ordinal order before retiring proofs.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < properties.Count; index++)
            {
                var property = properties[index];
                if (!GraphRelationalMutationState.HostLifecycle.SameStoredValue(
                    property,
                    original.Value(property),
                    current.Value(property)))
                {
                    throw Invalid("The Host callback changed the protected edge.");
                }
            }
        }
    }
}
