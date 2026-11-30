namespace Doka.EntityFrameworkCore.Graph;

internal abstract partial class GraphRelationalMutationExecutor : IGraphLifecycleExecutor
{
    public GraphSupport InspectNodeSupport<TGraphKey, TNodeKey, TEdgeKey>(
        GraphMutationBinding<TGraphKey> binding,
        GraphNodeMutationOperation operation,
        string? dataName,
        Type? dataType
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        binding.Validate();

        if (!Enum.IsDefined(operation))
        {
            throw new ArgumentOutOfRangeException(nameof(operation));
        }

        var common = InspectCommon<TGraphKey, TNodeKey, TEdgeKey>(
            binding,
            GraphEdgeMutationOperation.Ensure,
            null,
            null);

        if (binding.Descriptor.Sources.All(source =>
            source.Kind is not (GraphSourceKind.Node or GraphSourceKind.HostNode)))
        {
            return new GraphSupport(
                GraphSupportStatus.Unsupported,
                [new GraphSupportRequirement("MappedNodeParticipationRequired")]);
        }

        if (dataName is not null
            && binding.Descriptor.Sources.All(source =>
                !(source.Kind is GraphSourceKind.Node or GraphSourceKind.HostNode
                    && source.Roles.Any(role =>
                        role.Kind is GraphRoleKind.DataAssignment
                        && role.Name == dataName
                        && role.ValueType == dataType))))
        {
            return new GraphSupport(
                GraphSupportStatus.Unsupported,
                [new GraphSupportRequirement("MappedNodeDataRequired")]);
        }

        return GraphQueryQualification.Combine(
            common,
            new GraphSupport(
                GraphSupportStatus.Conditional,
                [new GraphSupportRequirement("CompatibleProtectedNativeHostMutationTransactionRequired")]));
    }

    public GraphSupport InspectInstanceSupport<TGraphKey, TNodeKey, TEdgeKey>(
        GraphMutationBinding<TGraphKey> binding,
        GraphInstanceMutationOperation operation
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        binding.Validate();

        if (!Enum.IsDefined(operation))
        {
            throw new ArgumentOutOfRangeException(nameof(operation));
        }

        var common = InspectCommon<TGraphKey, TNodeKey, TEdgeKey>(
            binding,
            GraphEdgeMutationOperation.Remove,
            null,
            null);

        if (operation is not (GraphInstanceMutationOperation.ClearEdges or GraphInstanceMutationOperation.ReadVersion)
            && binding.Descriptor.Sources.All(source => source.Kind is not GraphSourceKind.Instance))
        {
            return new GraphSupport(
                GraphSupportStatus.Unsupported,
                [new GraphSupportRequirement("DeclaredInstanceLifetimeOwnerRequired")]);
        }

        if (operation is GraphInstanceMutationOperation.End
            && binding.Descriptor.Sources.All(source =>
                !(source.Kind is GraphSourceKind.Instance && source.GraphOwned)))
        {
            return new GraphSupport(
                GraphSupportStatus.Unsupported,
                [new GraphSupportRequirement("GraphOwnedInstanceLifecycleRequired")]);
        }

        return GraphQueryQualification.Combine(
            common,
            new GraphSupport(
                GraphSupportStatus.Conditional,
                [new GraphSupportRequirement("CompatibleProtectedNativeHostMutationTransactionRequired")]));
    }

    public Task<GraphNodeAddReceipt<TGraphKey, TNodeKey>> EnsureNodeAsync<TGraphKey, TNodeKey, TEdgeKey>(
        GraphNodeRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull => RunAsync(
        request.Binding,
        (store, callbackCancellationToken) =>
            EnsureNodeAsync<TGraphKey, TNodeKey, TEdgeKey, GraphNoData>(
                store,
                request,
                null,
                callbackCancellationToken),
        cancellationToken);

    public Task<GraphNodeAddReceipt<TGraphKey, TNodeKey>> EnsureNodeAsync<TGraphKey, TNodeKey, TEdgeKey, TData>(
        GraphNodeRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        GraphData<TData> mapping,
        TData values,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull => RunAsync(
        request.Binding,
        (store, callbackCancellationToken) => EnsureNodeAsync(
            store,
            request,
            new GraphMutationValues.Input<TData>(mapping, values),
            callbackCancellationToken),
        cancellationToken);

    public Task<GraphChangeReceipt> ChangeNodeDataAsync<TGraphKey, TNodeKey, TEdgeKey, TData>(
        GraphNodeDataChangeRequest<TGraphKey, TNodeKey, TEdgeKey, TData> request,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull => RunAsync(
        request.Operation.Binding,
        async (store, callbackCancellationToken) =>
        {
            using var row = await RequiredNodeAsync(
                    store,
                    request.Operation.Binding.GraphInstance,
                    request.Operation.KeyCarrier,
                    callbackCancellationToken)
                .ConfigureAwait(false);

            await store
                .RequireVersionsAsync(
                    request.Operation.Binding.VersionPreconditions,
                    GraphVersionRole.Node,
                    request.Operation.KeyCarrier,
                    callbackCancellationToken)
                .ConfigureAwait(false);

            using var claims = request.Changes is { } changes
                ? GraphMutationValues.ReadChanges(
                    row.Source,
                    request.Mapping,
                    changes(new GraphDataChanges<TData>())
                    ?? throw new ArgumentException("The node data callback returned null."),
                    store.Execution)
                : new GraphMutationValues.Input<TData>(request.Mapping, request.Values).Read(
                    row.Source,
                    store.Execution);

            var receipt = await AssignAsync(
                    store,
                    row,
                    claims.Values,
                    request.Operation.KeyCarrier,
                    callbackCancellationToken)
                .ConfigureAwait(false);

            if (receipt.Outcome is GraphChangeOutcome.Changed)
            {
                await GraphNodeIndexDirectMutation
                    .PublishAsync(
                        store.Binding,
                        store.GraphKey,
                        store.ReadSession,
                        row.Source,
                        claims.Values,
                        callbackCancellationToken)
                    .ConfigureAwait(false);
            }

            return receipt;
        },
        cancellationToken);

    public Task<GraphNodeRemoveReceipt<TGraphKey, TNodeKey>> RemoveNodeAsync<TGraphKey, TNodeKey, TEdgeKey>(
        GraphNodeRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull => RunAsync(
        request.Binding,
        (store, callbackCancellationToken) => RemoveNodeAsync(store, request, true, callbackCancellationToken),
        cancellationToken);

    public Task<GraphRemoveBatchReceipt> ClearEdgesAsync<TGraphKey, TNodeKey, TEdgeKey>(
        GraphInstanceRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull => RunAsync(
        request.Binding,
        async (store, callbackCancellationToken) =>
        {
            await store
                .RequireVersionsAsync(
                    request.Binding.VersionPreconditions,
                    GraphVersionRole.Instance,
                    null,
                    callbackCancellationToken)
                .ConfigureAwait(false);

            return await ClearEdgesAsync<TGraphKey, TNodeKey, TEdgeKey>(
                    store,
                    request.Binding,
                    callbackCancellationToken)
                .ConfigureAwait(false);
        },
        cancellationToken);

    public Task<GraphInstanceEndReceipt<TGraphKey>> EndInstanceAsync<TGraphKey, TNodeKey, TEdgeKey>(
        GraphInstanceRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull => RunAsync(
        request.Binding,
        async (store, callbackCancellationToken) =>
        {
            await store
                .RequireVersionsAsync(
                    request.Binding.VersionPreconditions,
                    GraphVersionRole.Instance,
                    null,
                    callbackCancellationToken)
                .ConfigureAwait(false);

            GraphQueryQualification.EnsureExecutable(
                InspectInstanceSupport<TGraphKey, TNodeKey, TEdgeKey>(request.Binding, request.Operation));

            using var actualInstance = await GraphRelationalVersions
                .InstanceAsync(store, callbackCancellationToken)
                .ConfigureAwait(false);

            if (actualInstance is null)
            {
                throw new GraphMutationRejectedException(
                    GraphMutationRejectionReason.HostLifecycleRequired,
                    "Instance end requires its actual persistent lifetime owner.");
            }

            if (request.HostChange is null
                && !actualInstance.Source.GraphOwned)
            {
                throw new GraphMutationRejectedException(
                    GraphMutationRejectionReason.HostLifecycleRequired,
                    "Ending a Host-owned instance requires the explicit lifecycle callback.");
            }

            await store
                .PrepareDatabaseBeforeImagesAsync(callbackCancellationToken)
                .ConfigureAwait(false);

            using var ending = GraphRelationalVersions.BeginInstanceEnd(store);
            _ = await ClearEdgesAsync<TGraphKey, TNodeKey, TEdgeKey>(store, request.Binding, callbackCancellationToken)
                .ConfigureAwait(false);

            // WHY: Keep ordered index access to end configured node and instance populations in their existing
            // source order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < request.Binding.Descriptor.Sources.Count; index++)
            {
                var source = request.Binding.Descriptor.Sources[index];

                if (source.Kind is not GraphSourceKind.Node)
                {
                    continue;
                }

                await foreach (var row in store
                    .ReadScanRowsAsync(source, null, callbackCancellationToken)

                    // WHY: ReadScanRowsAsync already receives the same token;
                    // keep the enumeration cancellation contract explicit.
                    // ReSharper disable once RedundantWithCancellation
                    .WithCancellation(callbackCancellationToken)
                    .ConfigureAwait(false))
                {
                    using (row)
                    {
                        var node = await store
                            .ReadKeyAsync<TNodeKey>(row, source.Key!, callbackCancellationToken)
                            .ConfigureAwait(false);

                        _ = await RemoveNodeAsync(
                                store,
                                new GraphNodeRequest<TGraphKey, TNodeKey, TEdgeKey>(
                                    request.Binding.WithoutVersion(),
                                    node,
                                    GraphNodeMutationOperation.Remove,
                                    null),
                                false,
                                callbackCancellationToken)
                            .ConfigureAwait(false);
                    }
                }
            }

            if (request.HostChange is { } hostChange)
            {
                using var lifecycle = GraphRelationalMutationState.BeginHostLifecycle(store);

                // WHY: Keep ordered index access to end configured node and instance populations in their existing
                // source order.
                // ReSharper disable once ForCanBeConvertedToForeach
                for (var ownerIndex = 0; ownerIndex < request.Binding.Descriptor.Sources.Count; ownerIndex++)
                {
                    var source = request.Binding.Descriptor.Sources[ownerIndex];

                    if (source.Kind is not GraphSourceKind.Instance)
                    {
                        continue;
                    }

                    await foreach (var row in store
                        .ReadScanRowsAsync(source, null, callbackCancellationToken)

                        // WHY: ReadScanRowsAsync already receives the same token;
                        // keep the enumeration cancellation contract explicit.
                        // ReSharper disable once RedundantWithCancellation
                        .WithCancellation(callbackCancellationToken)
                        .ConfigureAwait(false))
                    {
                        using (row)
                        {
                            await GraphRelationalVersions
                                .PrepareDeleteAsync(store, row, callbackCancellationToken)
                                .ConfigureAwait(false);
                        }
                    }
                }

                await hostChange(callbackCancellationToken)
                    .ConfigureAwait(false);

                lifecycle.Complete();
                using var remaining = await GraphRelationalVersions
                    .InstanceAsync(store, callbackCancellationToken)
                    .ConfigureAwait(false);

                if (remaining is not null)
                {
                    throw GraphRelationalMutationRows.Invariant(
                        "The Host callback did not withdraw the actual persistent graph-instance owner.");
                }
            }

            // WHY: Keep ordered index access to end configured node and instance populations in their existing
            // source order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < request.Binding.Descriptor.Sources.Count; index++)
            {
                var source = request.Binding.Descriptor.Sources[index];

                if (source.Kind is not GraphSourceKind.Instance)
                {
                    continue;
                }

                await foreach (var row in store
                    .ReadScanRowsAsync(source, null, callbackCancellationToken)

                    // WHY: ReadScanRowsAsync already receives the same token;
                    // keep the enumeration cancellation contract explicit.
                    // ReSharper disable once RedundantWithCancellation
                    .WithCancellation(callbackCancellationToken)
                    .ConfigureAwait(false))
                {
                    using (row)
                    {
                        if (!source.GraphOwned)
                        {
                            throw new GraphMutationRejectedException(
                                GraphMutationRejectionReason.HostLifecycleRequired,
                                "The Host callback must explicitly remove its owned graph instance.");
                        }

                        await GraphRelationalMutationRows
                            .CaptureKeysAsync(store, row, callbackCancellationToken)
                            .ConfigureAwait(false);

                        if (await store
                                .DeleteAsync(row, callbackCancellationToken)
                                .ConfigureAwait(false)
                            != 1)
                        {
                            throw GraphRelationalMutationRows.Invariant("Instance end lost its protected owner.");
                        }

                        await store
                            .FinishDerivedStateAsync(row, null, callbackCancellationToken)
                            .ConfigureAwait(false);
                    }
                }
            }

            await ending
                .CompleteAsync(callbackCancellationToken)
                .ConfigureAwait(false);

            await store
                .RecordInstanceChangedAsync(callbackCancellationToken)
                .ConfigureAwait(false);

            await GraphRelationalVersions
                .RetireInstanceAsync(store, callbackCancellationToken)
                .ConfigureAwait(false);

            await GraphRelationalAdjacencyState
                .EndAsync(store, callbackCancellationToken)
                .ConfigureAwait(false);

            await GraphNodeIndexDirectMutation
                .EndAsync(
                    store.Binding,
                    store.GraphKey,
                    store.ReadSession,
                    callbackCancellationToken)
                .ConfigureAwait(false);

            if (_active is { } frame)
            {
                // WHY: Only this verified lifecycle operation can select the native empty final delta.
                frame.Ended = true;
            }

            Changed();

            return new GraphInstanceEndReceipt<TGraphKey>(request.Binding.Graph);
        },
        cancellationToken);

    // WHY: Structure-only creation binds TData to GraphNoData and supplies no input; it shares
    // lifecycle handling without allocating a payload. Typed calls retain their actual data type.
    private async ValueTask<GraphNodeAddReceipt<TGraphKey, TNodeKey>> EnsureNodeAsync<TGraphKey, TNodeKey, TEdgeKey,
        TData>(
        GraphRelationalMutationStore store,
        GraphNodeRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        GraphMutationValues.Input<TData>? input,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        await store
            .RequireVersionsAsync(
                request.Binding.VersionPreconditions,
                GraphVersionRole.Node,
                request.KeyCarrier,
                cancellationToken)
            .ConfigureAwait(false);

        using var existing = await GraphRelationalMutationRows
            .FindNodeAsync(store, store.GraphKey, request.KeyCarrier, cancellationToken)
            .ConfigureAwait(false);

        if (existing is not null)
        {
            using var claims = input?.Read(existing.Source, store.Execution);

            if (claims is not null
                && !await store
                    .MatchAsync(existing, claims.Values, cancellationToken)
                    .ConfigureAwait(false))
            {
                throw new GraphMutationRejectedException(
                    GraphMutationRejectionReason.DataConflict,
                    "The existing node does not satisfy the explicit data claim.");
            }

            var canonical = await store
                .ReadKeyAsync<TNodeKey>(existing, existing.Source.Key!, cancellationToken)
                .ConfigureAwait(false);

            return new GraphNodeAddReceipt<TGraphKey, TNodeKey>(
                GraphAddOutcome.AlreadyPresent,
                new NodeReference<TGraphKey, TNodeKey>(request.Binding.Graph, canonical));
        }

        using var hostLifecycle = request.HostChange is null
            ? null
            : GraphRelationalMutationState.BeginHostLifecycle(store);

        if (request.HostChange is { } hostChange)
        {
            await hostChange(cancellationToken)
                .ConfigureAwait(false);

            hostLifecycle!.Complete();
        }
        else
        {
            GraphSourceDescriptor? selected = null;
            Dictionary<IProperty, object?>? structure = null;

            // WHY: Keep ordered index access to prepare configured node values in their frozen source order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < request.Binding.Descriptor.Sources.Count; index++)
            {
                var source = request.Binding.Descriptor.Sources[index];

                if (source.Kind is not GraphSourceKind.Node
                    || (input is not null && !input.IsMapped(source)))
                {
                    continue;
                }

                var candidate = await GraphRelationalMutationRows
                    .StructureAsync(
                        store,
                        source,
                        store.GraphKey,
                        request.KeyCarrier,
                        null,
                        null,
                        null,
                        cancellationToken)
                    .ConfigureAwait(false);

                if (candidate is null)
                {
                    continue;
                }

                if (selected is not null)
                {
                    throw new GraphQueryException(
                        GraphQueryFailureReason.UnsupportedCombination,
                        "More than one graph-owned source can create the complete node participation.");
                }

                selected = source;
                structure = candidate;
            }

            if (selected is null
                || structure is null)
            {
                throw new GraphMutationRejectedException(
                    GraphMutationRejectionReason.HostLifecycleRequired,
                    "Node creation requires an explicit Host lifecycle callback or a graph-owned source.");
            }

            using var claims = input?.Read(selected, store.Execution);
            var values = GraphMutationValues.CreationValues(selected, structure, claims?.Values);
            _ = await store
                .InsertAsync(selected, values, selected.Metadata.FindPrimaryKey()!.Properties, cancellationToken)
                .ConfigureAwait(false);
        }

        using var added = await RequiredNodeAsync(store, store.GraphKey, request.KeyCarrier, cancellationToken)
            .ConfigureAwait(false);

        var key = await store
            .ReadKeyAsync<TNodeKey>(added, added.Source.Key!, cancellationToken)
            .ConfigureAwait(false);

        await store
            .FinishDerivedStateAsync(null, added, cancellationToken)
            .ConfigureAwait(false);

        await store
            .RecordChangedAsync<TNodeKey>(GraphSourceKind.Node, cancellationToken)
            .ConfigureAwait(false);

        await GraphNodeIndexDirectMutation
            .PublishAsync(
                store.Binding,
                store.GraphKey,
                store.ReadSession,
                added.Source,
                null,
                cancellationToken)
            .ConfigureAwait(false);

        Changed();

        return new GraphNodeAddReceipt<TGraphKey, TNodeKey>(
            GraphAddOutcome.Added,
            new NodeReference<TGraphKey, TNodeKey>(request.Binding.Graph, key));
    }

    private async ValueTask<GraphNodeRemoveReceipt<TGraphKey, TNodeKey>> RemoveNodeAsync<TGraphKey, TNodeKey, TEdgeKey>(
        GraphRelationalMutationStore store,
        GraphNodeRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        bool publishIndexes,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        await store
            .RequireVersionsAsync(
                request.Binding.VersionPreconditions,
                GraphVersionRole.Node,
                request.KeyCarrier,
                cancellationToken)
            .ConfigureAwait(false);

        using var owner = await GraphRelationalMutationRows
            .FindNodeAsync(store, store.GraphKey, request.KeyCarrier, cancellationToken)
            .ConfigureAwait(false);

        var reference = new NodeReference<TGraphKey, TNodeKey>(
            request.Binding.Graph,
            owner is null
                ? request.Key
                : await store
                    .ReadKeyAsync<TNodeKey>(owner, owner.Source.Key!, cancellationToken)
                    .ConfigureAwait(false));

        if (owner is null)
        {
            return new GraphNodeRemoveReceipt<TGraphKey, TNodeKey>(GraphRemoveOutcome.AlreadyAbsent, reference);
        }

        var nodeKey = GraphSourceKey.Of(reference.Key);

        var detach = request.Operation is GraphNodeMutationOperation.Detach
            or GraphNodeMutationOperation.DetachUsingHost;

        if (detach || store.Binding.Descriptor.Sources.Any(source => source.OwnerPath == owner.Source.Path))
        {
            await store
                .PrepareDatabaseBeforeImagesAsync(cancellationToken)
                .ConfigureAwait(false);
        }

        // WHY: Keep ordered index access to process selected node sources in their stored order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < request.Binding.Descriptor.Sources.Count; index++)
        {
            var source = request.Binding.Descriptor.Sources[index];

            if (source.Kind is not GraphSourceKind.Edge)
            {
                continue;
            }

            for (var endpointIndex = 0; endpointIndex < 2; endpointIndex++)
            {
                var endpoint = endpointIndex == 0
                    ? source.SourceKey!
                    : source.TargetKey!;

                var predicates = await store
                    .BindKeyAsync(source, endpoint, nodeKey, cancellationToken)
                    .ConfigureAwait(false);

                if (predicates is null)
                {
                    continue;
                }

                await foreach (var edge in store
                    .ReadScanRowsAsync(source, predicates, cancellationToken)

                    // WHY: ReadScanRowsAsync already receives the same token;
                    // keep the enumeration cancellation contract explicit.
                    // ReSharper disable once RedundantWithCancellation
                    .WithCancellation(cancellationToken)
                    .ConfigureAwait(false))
                {
                    using (edge)
                    {
                        if (!detach)
                        {
                            throw new GraphMutationRejectedException(
                                GraphMutationRejectionReason.NodeHasEdges,
                                "The node has participating incident edges.");
                        }

                        var actual = await GraphRelationalMutationRows
                            .ReferenceAsync<TGraphKey, TNodeKey, TEdgeKey>(
                                store,
                                request.Binding,
                                edge,
                                cancellationToken)
                            .ConfigureAwait(false);

                        _ = await RemoveAsync(
                                store,
                                new GraphEdgeRemoveRequest<TGraphKey, TNodeKey, TEdgeKey>(
                                    request.Binding.WithoutVersion(),
                                    actual.Key,
                                    default),
                                cancellationToken)
                            .ConfigureAwait(false);
                    }
                }
            }
        }

        await GraphRelationalMutationRows
            .CaptureKeysAsync(store, owner, cancellationToken)
            .ConfigureAwait(false);

        await DeleteOwnerFeaturesAsync(store, owner, nodeKey, cancellationToken)
            .ConfigureAwait(false);

        using var hostLifecycle = request.HostChange is null
            ? null
            : GraphRelationalMutationState.BeginHostLifecycle(store);

        if (request.HostChange is { } hostChange)
        {
            await GraphRelationalVersions
                .PrepareDeleteAsync(store, owner, cancellationToken)
                .ConfigureAwait(false);

            await hostChange(cancellationToken)
                .ConfigureAwait(false);

            hostLifecycle!.Complete();

            using var remaining = await GraphRelationalMutationRows
                .FindNodeAsync(store, store.GraphKey, nodeKey, cancellationToken)
                .ConfigureAwait(false);

            if (remaining is not null)
            {
                throw GraphRelationalMutationRows.Invariant("The Host callback did not remove node participation.");
            }
        }
        else
        {
            if (owner.Source.Kind is GraphSourceKind.HostNode)
            {
                throw new GraphMutationRejectedException(
                    GraphMutationRejectionReason.HostLifecycleRequired,
                    "Removing Host-owned node participation requires its explicit lifecycle callback.");
            }

            if (await store
                    .DeleteAsync(owner, cancellationToken)
                    .ConfigureAwait(false)
                != 1)
            {
                throw GraphRelationalMutationRows.Invariant("Node removal lost its protected physical owner.");
            }
        }

        await store
            .FinishDerivedStateAsync(owner, null, cancellationToken)
            .ConfigureAwait(false);

        await store
            .RecordChangedAsync<TNodeKey>(GraphSourceKind.Node, cancellationToken)
            .ConfigureAwait(false);

        if (publishIndexes)
        {
            // WHY: Instance end uses the same remover but retires each index once after its final node withdrawal.
            await GraphNodeIndexDirectMutation
                .PublishAsync(
                    store.Binding,
                    store.GraphKey,
                    store.ReadSession,
                    owner.Source,
                    null,
                    cancellationToken)
                .ConfigureAwait(false);
        }

        Changed();

        return new GraphNodeRemoveReceipt<TGraphKey, TNodeKey>(GraphRemoveOutcome.Removed, reference);
    }

    private async ValueTask<GraphRemoveBatchReceipt> ClearEdgesAsync<TGraphKey, TNodeKey, TEdgeKey>(
        GraphRelationalMutationStore store,
        GraphMutationBinding<TGraphKey> binding,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        await store
            .PrepareDatabaseBeforeImagesAsync(cancellationToken)
            .ConfigureAwait(false);

        long removed = 0;

        // WHY: Keep ordered index access to clear configured edge populations in their frozen source order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < binding.Descriptor.Sources.Count; index++)
        {
            var source = binding.Descriptor.Sources[index];

            if (source.Kind is not GraphSourceKind.Edge)
            {
                continue;
            }

            await foreach (var edge in store
                .ReadScanRowsAsync(source, null, cancellationToken)

                // WHY: ReadScanRowsAsync already receives the same token;
                // keep the enumeration cancellation contract explicit.
                // ReSharper disable once RedundantWithCancellation
                .WithCancellation(cancellationToken)
                .ConfigureAwait(false))
            {
                using (edge)
                {
                    var actual = await GraphRelationalMutationRows
                        .ReferenceAsync<TGraphKey, TNodeKey, TEdgeKey>(store, binding, edge, cancellationToken)
                        .ConfigureAwait(false);

                    var receipt = await RemoveAsync(
                            store,
                            new GraphEdgeRemoveRequest<TGraphKey, TNodeKey, TEdgeKey>(
                                binding.WithoutVersion(),
                                actual.Key,
                                default),
                            cancellationToken)
                        .ConfigureAwait(false);

                    if (receipt.Outcome is GraphRemoveOutcome.Removed)
                    {
                        removed = checked(removed + 1);
                    }
                }
            }
        }

        return new GraphRemoveBatchReceipt(removed);
    }
}
