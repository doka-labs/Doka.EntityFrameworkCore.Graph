namespace Doka.EntityFrameworkCore.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal abstract partial class GraphRelationalMutationExecutor
{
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

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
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
}
