namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Owns explicit relationship clearing and graph-instance end in one actual native frame.</summary>
internal static class MySqlGraphInstanceWriter
{
    internal static GraphSupport Inspect<TGraphKey, TNodeKey, TEdgeKey>(
        GraphMutationBinding<TGraphKey> binding,
        GraphInstanceMutationOperation operation
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        if (!Enum.IsDefined(operation))
        {
            throw new ArgumentOutOfRangeException(nameof(operation));
        }

        var support = GraphQueryQualification.Combine(
            GraphMutationExecutor.InspectCommon<TGraphKey, TNodeKey, TEdgeKey>(
                binding,
                GraphEdgeMutationOperation.Remove,
                null,
                null),
            MySqlGraphEdgeWriter.Inspect(
                binding,
                requireOriginalSource: false));

        if (operation is not GraphInstanceMutationOperation.ClearEdges
            && binding.Descriptor.Sources.All(source => source.Kind is not GraphSourceKind.Instance))
        {
            return GraphQueryQualification.Combine(
                support,
                new GraphSupport(
                    GraphSupportStatus.Unsupported,
                    [new GraphSupportRequirement("DeclaredInstanceLifetimeOwnerRequired")]));
        }

        if (operation is GraphInstanceMutationOperation.End
            && binding.Descriptor.Sources.All(source =>
                !(source.Kind is GraphSourceKind.Instance && source.GraphOwned)))
        {
            return GraphQueryQualification.Combine(
                support,
                new GraphSupport(
                    GraphSupportStatus.Unsupported,
                    [new GraphSupportRequirement("GraphOwnedInstanceLifecycleRequired")]));
        }

        return support;
    }

    internal static Task<GraphRemoveBatchReceipt> ClearAsync<TGraphKey, TNodeKey, TEdgeKey>(
        GraphInstanceRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        GraphQueryQualification.EnsureExecutable(
            Inspect<TGraphKey, TNodeKey, TEdgeKey>(
                request.Binding,
                request.Operation));

        return MySqlGraphMutationBoundaryRunner.RunAsync(
            new ClearUnit<TGraphKey, TNodeKey, TEdgeKey>(
                request,
                cancellationToken),
            cancellationToken);
    }

    internal static Task<GraphInstanceEndReceipt<TGraphKey>> EndAsync<TGraphKey, TNodeKey, TEdgeKey>(
        GraphInstanceRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        GraphQueryQualification.EnsureExecutable(
            Inspect<TGraphKey, TNodeKey, TEdgeKey>(
                request.Binding,
                request.Operation));

        return MySqlGraphMutationBoundaryRunner.RunAsync(
            new EndUnit<TGraphKey, TNodeKey, TEdgeKey>(
                request,
                cancellationToken),
            cancellationToken);
    }

    private sealed class ClearUnit<TGraphKey, TNodeKey, TEdgeKey>
        : MySqlGraphLifecycleUnit<TGraphKey, GraphRemoveBatchReceipt>
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        private readonly GraphInstanceRequest<TGraphKey, TNodeKey, TEdgeKey> _request;

        internal ClearUnit(
            GraphInstanceRequest<TGraphKey, TNodeKey, TEdgeKey> request,
            CancellationToken cancellationToken
        ) : base(request.Binding, cancellationToken)
        {
            _request = request;
        }

        public override async ValueTask<GraphRemoveBatchReceipt> ExecuteAsync(
            MySqlGraphMutationScope scope,
            CancellationToken cancellationToken
        )
        {
            await ProtectAsync(scope, _request, cancellationToken)
                .ConfigureAwait(false);

            var protection = Protection!;
            await MySqlGraphVersions
                .RequireAsync(
                    scope,
                    protection,
                    OperationBinding,
                    GraphVersionRole.Instance,
                    null,
                    cancellationToken)
                .ConfigureAwait(false);

            var originals = await CaptureSourcesAsync(GraphSourceKind.Edge, cancellationToken)
                .ConfigureAwait(false);

            // WHY: ExecuteAsync walks originals in stored order, completing each native operation before advancing.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < originals.Count; index++)
            {
                await AffectAsync(originals[index], cancellationToken)
                    .ConfigureAwait(false);
            }

            await PrepareLifecycleRetirementsAsync(originals, cancellationToken)
                .ConfigureAwait(false);

            if (originals.Count != 0)
            {
                RequireAtomicEffects(scope);
            }

            SealSourceBefore();

            // WHY: ExecuteAsync walks originals in stored order, completing each native operation before advancing.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < originals.Count; index++)
            {
                await DeleteOriginalAsync<TNodeKey, TEdgeKey>(originals[index], cancellationToken)
                    .ConfigureAwait(false);
            }

            await VerifyLifecycleProofsAsync(originals.Count != 0, cancellationToken)
                .ConfigureAwait(false);

            if (originals.Count != 0)
            {
                MySqlGraphMutationGroup.MarkChanged(scope);
            }

            return new GraphRemoveBatchReceipt(originals.Count);
        }
    }

    private sealed class EndUnit<TGraphKey, TNodeKey, TEdgeKey>
        : MySqlGraphLifecycleUnit<TGraphKey, GraphInstanceEndReceipt<TGraphKey>>
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        private readonly GraphInstanceRequest<TGraphKey, TNodeKey, TEdgeKey> _request;

        internal EndUnit(
            GraphInstanceRequest<TGraphKey, TNodeKey, TEdgeKey> request,
            CancellationToken cancellationToken
        ) : base(request.Binding, cancellationToken)
        {
            _request = request;
        }

        protected override bool EndsInstance => true;

        private void RequireEndableOwners(
            IReadOnlyList<MySqlGraphWriteProtection.ProtectedRow> owners
        )
        {
            if (owners.Count == 0)
            {
                throw new GraphMutationRejectedException(
                    GraphMutationRejectionReason.HostLifecycleRequired,
                    "Instance end requires a declared persistent instance lifetime owner.");
            }

            if (_request.HostChange is null
                && owners.Any(owner => !owner.Source.GraphOwned))
            {
                throw new GraphMutationRejectedException(
                    GraphMutationRejectionReason.HostLifecycleRequired,
                    "Ending a Host-owned instance requires the explicit Host lifecycle callback.");
            }
        }

        private static List<MySqlGraphWriteProtection.ProtectedRow> Retiring(
            IReadOnlyList<MySqlGraphWriteProtection.ProtectedRow> originals,
            IReadOnlyList<MySqlGraphWriteProtection.ProtectedRow> nodes,
            IReadOnlyList<MySqlGraphWriteProtection.ProtectedRow> owners
        )
        {
            var retiring = new List<MySqlGraphWriteProtection.ProtectedRow>(
                originals.Count + nodes.Count + owners.Count);

            retiring.AddRange(originals);
            retiring.AddRange(nodes);
            retiring.AddRange(owners);

            return retiring;
        }

        // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
        // async helper would allocate that helper's state machine on every suspending call.
        public override async ValueTask<GraphInstanceEndReceipt<TGraphKey>> ExecuteAsync(
            MySqlGraphMutationScope scope,
            CancellationToken cancellationToken
        )
        {
            await ProtectAsync(scope, _request, cancellationToken)
                .ConfigureAwait(false);

            var protection = Protection!;
            await MySqlGraphVersions
                .RequireAsync(
                    scope,
                    protection,
                    OperationBinding,
                    GraphVersionRole.Instance,
                    null,
                    cancellationToken)
                .ConfigureAwait(false);

            var owners = await CaptureSourcesAsync(GraphSourceKind.Instance, cancellationToken)
                .ConfigureAwait(false);

            RequireEndableOwners(owners);

            var originals = await CaptureSourcesAsync(GraphSourceKind.Edge, cancellationToken)
                .ConfigureAwait(false);

            var nodes = await CaptureSourcesAsync(GraphSourceKind.Node, cancellationToken)
                .ConfigureAwait(false);

            // WHY: ExecuteAsync walks originals in stored order, completing each native operation before advancing.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < originals.Count; index++)
            {
                await AffectAsync(originals[index], cancellationToken)
                    .ConfigureAwait(false);
            }

            // WHY: ExecuteAsync walks nodes in stored order, completing each native operation before advancing.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < nodes.Count; index++)
            {
                await AffectAsync(nodes[index], cancellationToken)
                    .ConfigureAwait(false);
            }

            // WHY: ExecuteAsync walks owners in stored order, completing each native operation before advancing.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < owners.Count; index++)
            {
                await AffectAsync(owners[index], cancellationToken)
                    .ConfigureAwait(false);
            }

            var retiring = Retiring(originals, nodes, owners);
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

            // WHY: ExecuteAsync walks nodes in stored order, completing each native operation before advancing.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < nodes.Count; index++)
            {
                await MySqlGraphAdjacencyStore
                    .RemoveLifecycleNodeAsync(protection, nodes[index], cancellationToken)
                    .ConfigureAwait(false);

                await DeleteAsync(nodes[index], cancellationToken)
                    .ConfigureAwait(false);
            }

            if (_request.HostChange is { } hostChange)
            {
                // WHY: ExecuteAsync walks owners in stored order, completing each native operation before advancing.
                // ReSharper disable once ForCanBeConvertedToForeach
                for (var index = 0; index < owners.Count; index++)
                {
                    await DeleteOwnedFeaturesAsync(owners[index], cancellationToken)
                        .ConfigureAwait(false);

                    await MySqlGraphVersions
                        .RetirePrivateAsync(protection, owners[index], cancellationToken)
                        .ConfigureAwait(false);
                }

                using (scope.BeginInstanceEnd(protection, owners))
                {
                    await MySqlGraphHostSaveCoordinator
                        .ExecuteHostCallbackAsync(
                            scope,
                            hostChange,
                            cancellationToken)
                        .ConfigureAwait(false);
                }

                await protection
                    .RequireLifecycleInstanceAbsentAsync(cancellationToken)
                    .ConfigureAwait(false);
            }
            else
            {
                // WHY: ExecuteAsync walks owners in stored order, completing each native operation before advancing.
                // ReSharper disable once ForCanBeConvertedToForeach
                for (var index = 0; index < owners.Count; index++)
                {
                    await DeleteAsync(owners[index], cancellationToken)
                        .ConfigureAwait(false);
                }
            }

            await MySqlGraphVersions
                .RetireInstancePrivateAsync(protection, cancellationToken)
                .ConfigureAwait(false);

            await MySqlGraphAdjacencyStore
                .EndLifecycleAsync(protection, cancellationToken)
                .ConfigureAwait(false);

            await VerifyLifecycleProofsAsync(true, cancellationToken)
                .ConfigureAwait(false);

            await scope
                .RecordEndedInstanceAsync(protection, owners, cancellationToken)
                .ConfigureAwait(false);

            if (Binding.Descriptor.NodeIndexes.Count != 0)
            {
                var indexSession = await MySqlGraphNodeIndexReadSession
                    .BorrowAsync(
                        scope,
                        Binding,
                        cancellationToken)
                    .ConfigureAwait(false);

                await using var indexSessionDisposal = indexSession.ConfigureAwait(false);

                await GraphNodeIndexDirectMutation
                    .EndAsync(
                        Binding,
                        OperationBinding.GraphInstance,
                        indexSession,
                        cancellationToken)
                    .ConfigureAwait(false);
            }

            MySqlGraphMutationGroup.MarkChanged(scope);

            return new GraphInstanceEndReceipt<TGraphKey>(OperationBinding.Graph);
        }
    }
}
