namespace Doka.EntityFrameworkCore.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal abstract partial class GraphRelationalMutationExecutor
{
    /// <summary>Ends the actual persistent instance after removing its edges, nodes and owner rows.</summary>

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    private async ValueTask<GraphInstanceEndReceipt<TGraphKey>> EndInstanceCoreAsync<TGraphKey, TNodeKey, TEdgeKey>(
        GraphRelationalMutationStore store,
        GraphInstanceRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        await store
            .RequireVersionsAsync(
                request.Binding.VersionPreconditions,
                GraphVersionRole.Instance,
                null,
                cancellationToken)
            .ConfigureAwait(false);

        GraphQueryQualification.EnsureExecutable(
            InspectInstanceSupport<TGraphKey, TNodeKey, TEdgeKey>(request.Binding, request.Operation));

        using var actualInstance = await GraphRelationalVersions
            .InstanceAsync(store, cancellationToken)
            .ConfigureAwait(false);

        RequireEndable(actualInstance, request.HostChange is not null);

        await store
            .PrepareDatabaseBeforeImagesAsync(cancellationToken)
            .ConfigureAwait(false);

        using var ending = GraphRelationalVersions.BeginInstanceEnd(store);
        _ = await ClearEdgesAsync<TGraphKey, TNodeKey, TEdgeKey>(store, request.Binding, cancellationToken)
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
                .ReadScanRowsAsync(source, null, cancellationToken)

                // WHY: ReadScanRowsAsync already receives the same token;
                // keep the enumeration cancellation contract explicit.
                // ReSharper disable once RedundantWithCancellation
                .WithCancellation(cancellationToken)
                .ConfigureAwait(false))
            {
                using (row)
                {
                    var node = await store
                        .ReadKeyAsync<TNodeKey>(row, source.Key!, cancellationToken)
                        .ConfigureAwait(false);

                    _ = await RemoveNodeAsync(
                            store,
                            new GraphNodeRequest<TGraphKey, TNodeKey, TEdgeKey>(
                                request.Binding.WithoutVersion(),
                                node,
                                GraphNodeMutationOperation.Remove,
                                null),
                            false,
                            cancellationToken)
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
                    .ReadScanRowsAsync(source, null, cancellationToken)

                    // WHY: ReadScanRowsAsync already receives the same token;
                    // keep the enumeration cancellation contract explicit.
                    // ReSharper disable once RedundantWithCancellation
                    .WithCancellation(cancellationToken)
                    .ConfigureAwait(false))
                {
                    using (row)
                    {
                        await GraphRelationalVersions
                            .PrepareDeleteAsync(store, row, cancellationToken)
                            .ConfigureAwait(false);
                    }
                }
            }

            await hostChange(cancellationToken)
                .ConfigureAwait(false);

            lifecycle.Complete();
            using var remaining = await GraphRelationalVersions
                .InstanceAsync(store, cancellationToken)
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
                .ReadScanRowsAsync(source, null, cancellationToken)

                // WHY: ReadScanRowsAsync already receives the same token;
                // keep the enumeration cancellation contract explicit.
                // ReSharper disable once RedundantWithCancellation
                .WithCancellation(cancellationToken)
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
                        .CaptureKeysAsync(store, row, cancellationToken)
                        .ConfigureAwait(false);

                    if (await store
                            .DeleteAsync(row, cancellationToken)
                            .ConfigureAwait(false)
                        != 1)
                    {
                        throw GraphRelationalMutationRows.Invariant("Instance end lost its protected owner.");
                    }

                    await store
                        .FinishDerivedStateAsync(row, null, cancellationToken)
                        .ConfigureAwait(false);
                }
            }
        }

        await ending
            .CompleteAsync(cancellationToken)
            .ConfigureAwait(false);

        await store
            .RecordInstanceChangedAsync(cancellationToken)
            .ConfigureAwait(false);

        await GraphRelationalVersions
            .RetireInstanceAsync(store, cancellationToken)
            .ConfigureAwait(false);

        await GraphRelationalAdjacencyState
            .EndAsync(store, cancellationToken)
            .ConfigureAwait(false);

        await GraphNodeIndexDirectMutation
            .EndAsync(
                store.Binding,
                store.GraphKey,
                store.ReadSession,
                cancellationToken)
            .ConfigureAwait(false);

        if (_active is { } frame)
        {
            // WHY: Only this verified lifecycle operation can select the native empty final delta.
            frame.Ended = true;
        }

        Changed();

        return new GraphInstanceEndReceipt<TGraphKey>(request.Binding.Graph);
    }

    private static void RequireEndable(
        GraphRelationalMutationRow? actualInstance,
        bool hostChange
    )
    {
        if (actualInstance is null)
        {
            throw new GraphMutationRejectedException(
                GraphMutationRejectionReason.HostLifecycleRequired,
                "Instance end requires its actual persistent lifetime owner.");
        }

        if (!hostChange
            && !actualInstance.Source.GraphOwned)
        {
            throw new GraphMutationRejectedException(
                GraphMutationRejectionReason.HostLifecycleRequired,
                "Ending a Host-owned instance requires the explicit lifecycle callback.");
        }
    }
}
