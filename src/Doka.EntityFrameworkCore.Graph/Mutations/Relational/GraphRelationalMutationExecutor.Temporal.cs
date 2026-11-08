namespace Doka.EntityFrameworkCore.Graph;

internal abstract partial class GraphRelationalMutationExecutor : IGraphTemporalMutationExecutor
{
    /// <inheritdoc />
    public GraphSupport InspectTemporalSupport<TGraphKey, TNodeKey, TEdgeKey>(
        GraphMutationBinding<TGraphKey> binding,
        bool node,
        GraphAvailabilityMutationOperation operation,
        string? durationName
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        var common = InspectCommon<TGraphKey, TNodeKey, TEdgeKey>(
            binding,
            GraphEdgeMutationOperation.Ensure,
            null,
            null,
            explicitTemporalOperation: true);

        var sources = binding.Descriptor.Sources.Where(source => node
            ? source.Kind is GraphSourceKind.Node or GraphSourceKind.HostNode
            : source.Kind is GraphSourceKind.Edge);

        var mapped = sources.Any(source => durationName is null
            ? source.Roles.Any(role => role.Kind is GraphRoleKind.ValidityStart or GraphRoleKind.ValidityPresence)
            : source.Roles.Any(role => role.Name == durationName
                && role.Kind is GraphRoleKind.DurationRead or GraphRoleKind.DurationWrite));

        return GraphQueryQualification.Combine(
            common,
            mapped
                ? new GraphSupport(
                    GraphSupportStatus.Conditional,
                    [new GraphSupportRequirement("CompatibleProtectedNativeHostMutationTransactionRequired")])
                : new GraphSupport(
                    GraphSupportStatus.Unsupported,
                    [new GraphSupportRequirement("MappedWritableTemporalRoleRequired")]));
    }

    /// <inheritdoc />
    public Task<GraphChangeReceipt> ChangeTemporalAsync<TGraphKey, TNodeKey, TEdgeKey>(
        GraphTemporalMutationRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
        => RunAsync(
            request.Binding,
            async (store, callbackCancellationToken) =>
            {
                var key = request.Edge is { } edge
                    ? (object)edge.Key
                    : request.Node!.Key;

                var role = request.Edge is not null
                    ? GraphVersionRole.Edge
                    : GraphVersionRole.Node;

                using var owner = request.Edge is not null
                    ? await GraphRelationalMutationRows
                        .FindAsync(store, store.GraphKey, GraphSourceKind.Edge, key, callbackCancellationToken)
                        .ConfigureAwait(false)
                    ?? throw new GraphReferenceException(GraphReferenceRole.Edge, "The addressed edge is absent.")
                    : await RequiredNodeAsync(store, store.GraphKey, key, callbackCancellationToken)
                        .ConfigureAwait(false);

                var ownerKey = await GraphRelationalConfiguredValues
                    .OwnerKeyAsync(store, owner, callbackCancellationToken)
                    .ConfigureAwait(false);

                await store
                    .RequireVersionsAsync(request.Binding.VersionPreconditions,
                        role,
                        ownerKey,
                        callbackCancellationToken)
                    .ConfigureAwait(false);

                using var plan = await GraphRelationalTemporalWritePlan
                    .CreateAsync(
                        store,
                        owner,
                        request.Operation,
                        request.Windows,
                        request.DurationName,
                        request.Profile,
                        request.Constant,
                        callbackCancellationToken)
                    .ConfigureAwait(false);

                if (!plan.Changed)
                {
                    await GraphRelationalConfiguredValues
                        .ValidateOwnerAsync(store, owner, callbackCancellationToken)
                        .ConfigureAwait(false);

                    return new GraphChangeReceipt(GraphChangeOutcome.Unchanged);
                }

                EdgeReference<TGraphKey, TNodeKey, TEdgeKey>? reference = request.Edge is not null
                    ? await GraphRelationalMutationRows
                        .ReferenceAsync<TGraphKey, TNodeKey, TEdgeKey>(
                            store,
                            request.Binding,
                            owner,
                            callbackCancellationToken)
                        .ConfigureAwait(false)
                    : null;

                // WHY: A profile or recurrence replacement can change an unbounded child set. Capture
                // the native source hull before its first effect instead of accumulating client undo rows.
                if (plan.RequiresDatabaseBeforeImages)
                {
                    await store
                        .PrepareDatabaseBeforeImagesAsync(callbackCancellationToken)
                        .ConfigureAwait(false);
                }

                await plan
                    .ApplyAsync(callbackCancellationToken)
                    .ConfigureAwait(false);

                using var after = await ReloadAsync(store, owner, callbackCancellationToken)
                    .ConfigureAwait(false);

                await store
                    .FinishDerivedStateAsync(owner, after, callbackCancellationToken)
                    .ConfigureAwait(false);

                await store
                    .RecordChangedAsync(owner.Source.Kind, ownerKey, callbackCancellationToken)
                    .ConfigureAwait(false);

                Changed();

                if (reference is { } changedEdge)
                {
                    await RecordDirectAsync(GraphDirectEdgeChangeKind.DataChanged,
                            changedEdge,
                            callbackCancellationToken)
                        .ConfigureAwait(false);
                }

                return new GraphChangeReceipt(GraphChangeOutcome.Changed);
            },
            cancellationToken);
}
