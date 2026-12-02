namespace Doka.EntityFrameworkCore.Graph.MySql;

internal static partial class MySqlGraphNodeWriter
{
    private sealed class RemoveUnit<TGraphKey, TNodeKey, TEdgeKey>
        : MySqlGraphLifecycleUnit<TGraphKey, GraphNodeRemoveReceipt<TGraphKey, TNodeKey>>
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        private readonly GraphNodeRequest<TGraphKey, TNodeKey, TEdgeKey> _request;

        internal RemoveUnit(
            GraphNodeRequest<TGraphKey, TNodeKey, TEdgeKey> request,
            CancellationToken cancellationToken
        ) : base(request.Binding, cancellationToken)
        {
            _request = request;
        }

        // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
        // async helper would allocate that helper's state machine on every suspending call.
        public override async ValueTask<GraphNodeRemoveReceipt<TGraphKey, TNodeKey>> ExecuteAsync(
            MySqlGraphMutationScope scope,
            CancellationToken cancellationToken
        )
        {
            await ProtectAsync(scope, _request, cancellationToken)
                .ConfigureAwait(false);

            var protection = Protection!;
            var node = await protection
                .LifecycleNodeAsync(_request.KeyCarrier, true, cancellationToken)
                .ConfigureAwait(false);

            await MySqlGraphVersions
                .RequireAsync(
                    scope,
                    protection,
                    OperationBinding,
                    GraphVersionRole.Node,
                    _request.KeyCarrier,
                    cancellationToken)
                .ConfigureAwait(false);

            if (node is null)
            {
                SealSourceBefore();

                if (_request.HostChange is { } absentChange)
                {
                    RequireAtomicEffects(scope);
                    await MySqlGraphHostSaveCoordinator
                        .ExecuteHostCallbackAsync(
                            scope,
                            absentChange,
                            cancellationToken)
                        .ConfigureAwait(false);

                    if (await protection
                        .LifecycleNodeAsync(_request.KeyCarrier, false, cancellationToken)
                        .ConfigureAwait(false) is not null)
                    {
                        throw Invalid("The Host removal callback left the addressed node participating.");
                    }
                }

                await VerifyLifecycleProofsAsync(false, cancellationToken)
                    .ConfigureAwait(false);

                return Receipt(GraphRemoveOutcome.AlreadyAbsent);
            }

            if (_request.HostChange is null
                && node.Source.Kind is GraphSourceKind.HostNode)
            {
                throw new GraphMutationRejectedException(
                    GraphMutationRejectionReason.HostLifecycleRequired,
                    "Host population removal requires the supplied Host lifecycle callback.");
            }

            var originals = await protection
                .LifecycleIncidentAsync(node, cancellationToken)
                .ConfigureAwait(false);

            var detach = _request.Operation is GraphNodeMutationOperation.Detach
                or GraphNodeMutationOperation.DetachUsingHost;

            if (!detach
                && originals.Count != 0)
            {
                throw new GraphMutationRejectedException(
                    GraphMutationRejectionReason.NodeHasEdges,
                    "Restrict removal requires the node to have no participating incident original.");
            }

            await AffectAsync(node, cancellationToken)
                .ConfigureAwait(false);

            // WHY: ExecuteAsync walks originals in stored order, completing each native operation before advancing.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < originals.Count; index++)
            {
                await AffectAsync(originals[index], cancellationToken)
                    .ConfigureAwait(false);
            }

            var retiring = new List<MySqlGraphWriteProtection.ProtectedRow>(originals.Count + 1) { node };
            retiring.AddRange(originals);
            await PrepareLifecycleRetirementsAsync(retiring, cancellationToken)
                .ConfigureAwait(false);

            RequireAtomicEffects(scope);
            SealSourceBefore();

            // WHY: ExecuteAsync walks originals in stored order, completing each native operation before advancing.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < originals.Count; index++)
            {
                await DeleteOriginalAsync<TNodeKey, TEdgeKey>(originals[index], cancellationToken)
                    .ConfigureAwait(false);
            }

            await MySqlGraphAdjacencyStore
                .RemoveLifecycleNodeAsync(protection, node, cancellationToken)
                .ConfigureAwait(false);

            if (_request.HostChange is { } hostChange)
            {
                await DeleteOwnedFeaturesAsync(node, cancellationToken)
                    .ConfigureAwait(false);

                await MySqlGraphVersions
                    .RetirePrivateAsync(protection, node, cancellationToken)
                    .ConfigureAwait(false);

                await MySqlGraphHostSaveCoordinator
                    .ExecuteHostCallbackAsync(scope, hostChange, cancellationToken)
                    .ConfigureAwait(false);
            }
            else
            {
                await DeleteAsync(node, cancellationToken)
                    .ConfigureAwait(false);
            }

            if (await protection
                    .LifecycleNodeAsync(_request.KeyCarrier, false, cancellationToken)
                    .ConfigureAwait(false)
                is not null)
            {
                throw Invalid("The node still participates after its actual lifecycle removal.");
            }

            await VerifyLifecycleProofsAsync(true, cancellationToken)
                .ConfigureAwait(false);

            await PublishIndexesAsync(
                    scope,
                    Binding,
                    OperationBinding.GraphInstance,
                    node.Source,
                    null,
                    cancellationToken)
                .ConfigureAwait(false);

            MySqlGraphMutationGroup.MarkChanged(scope);

            return Receipt(GraphRemoveOutcome.Removed);
        }

        private GraphNodeRemoveReceipt<TGraphKey, TNodeKey> Receipt(
            GraphRemoveOutcome outcome
        ) => new(outcome, new NodeReference<TGraphKey, TNodeKey>(OperationBinding.Graph, _request.Key));
    }
}
