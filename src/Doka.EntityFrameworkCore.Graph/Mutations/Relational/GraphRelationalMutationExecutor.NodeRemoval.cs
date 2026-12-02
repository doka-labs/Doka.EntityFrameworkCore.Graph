namespace Doka.EntityFrameworkCore.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal abstract partial class GraphRelationalMutationExecutor
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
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
}
