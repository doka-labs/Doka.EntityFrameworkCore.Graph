namespace Doka.EntityFrameworkCore.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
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
        (store, callbackCancellationToken) => EndInstanceCoreAsync(store, request, callbackCancellationToken),
        cancellationToken);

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
