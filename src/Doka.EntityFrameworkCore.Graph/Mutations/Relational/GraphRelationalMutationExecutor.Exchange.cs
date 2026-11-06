namespace Doka.EntityFrameworkCore.Graph;

internal abstract partial class GraphRelationalMutationExecutor
{
    protected override Task<GraphExchangeReceipt<TGraphKey, TNodeKey, TEdgeKey>>
        ExecuteExchangeCoreAsync<TGraphKey, TNodeKey, TEdgeKey>(
            GraphEdgeExchangeRequest<TGraphKey, TNodeKey, TEdgeKey> request,
            CancellationToken cancellationToken
        ) =>
        RunAsync(
            request.Previous.Binding,
            (store, token) => ExchangeAsync(store, request, null, token),
            cancellationToken);

    protected override Task<GraphExchangeReceipt<TGraphKey, TNodeKey, TEdgeKey>>
        ExecuteExchangeCoreAsync<TGraphKey, TNodeKey, TEdgeKey, TData>(
            GraphEdgeExchangeRequest<TGraphKey, TNodeKey, TEdgeKey> request,
            GraphData<TData> mapping,
            TData values,
            CancellationToken cancellationToken
        ) => RunAsync(
        request.Previous.Binding,
        (store, token) =>
            ExchangeAsync(store, request, new GraphMutationValues.Input<TData>(mapping, values), token),
        cancellationToken);

    private async ValueTask<GraphExchangeReceipt<TGraphKey, TNodeKey, TEdgeKey>>
        ExchangeAsync<TGraphKey, TNodeKey, TEdgeKey>(
            GraphRelationalMutationStore store,
            GraphEdgeExchangeRequest<TGraphKey, TNodeKey, TEdgeKey> request,
            GraphMutationValues.IInput? input,
            CancellationToken token
        )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        var previousRequest = request.Previous;
        await store
            .RequireVersionsAsync(
                previousRequest.Binding.VersionPreconditions,
                GraphVersionRole.Edge,
                previousRequest.Key,
                token)
            .ConfigureAwait(false);

        using var previous = await GraphRelationalMutationRows
                .FindAsync(
                    store,
                    previousRequest.Binding.Graph.Key,
                    GraphSourceKind.Edge,
                    previousRequest.Key,
                    token)
                .ConfigureAwait(false)
            ?? throw new GraphReferenceException(
                GraphReferenceRole.Edge,
                "Atomic replacement requires its addressed predecessor.");

        if (store.Binding.Descriptor.Sources.Any(source => source.OwnerPath == previous.Source.Path))
        {
            // WHY: Replacement creates its new original before removing the old owner's unbounded
            // feature rows. The complete original relation must precede that first insertion.
            await store
                .PrepareDatabaseBeforeImagesAsync(token)
                .ConfigureAwait(false);
        }

        var old = await GraphRelationalMutationRows
            .ReferenceAsync<TGraphKey, TNodeKey, TEdgeKey>(
                store,
                previousRequest.Binding,
                previous,
                token)
            .ConfigureAwait(false);

        var binding = previousRequest.Binding.WithoutVersion();
        GraphEdgeAddReceipt<TGraphKey, TNodeKey, TEdgeKey> added;

        if (request.ReplacementKey.IsSpecified)
        {
            added = await EnsureAsync(
                    store,
                    new GraphEdgeAddRequest<TGraphKey, TNodeKey, TEdgeKey>(
                        binding,
                        request.ReplacementKey.Value,
                        request.Structure,
                        default),
                    input,
                    token)
                .ConfigureAwait(false);
        }
        else
        {
            added = new GraphEdgeAddReceipt<TGraphKey, TNodeKey, TEdgeKey>(
                GraphAddOutcome.Added,
                await CreateAsync(
                        store,
                        new GraphEdgeCreateRequest<TGraphKey, TNodeKey, TEdgeKey>(
                            binding,
                            request.Structure),
                        input,
                        token)
                    .ConfigureAwait(false));
        }

        using var current = await GraphRelationalMutationRows
                .FindAsync(
                    store,
                    binding.Graph.Key,
                    GraphSourceKind.Edge,
                    added.Edge.Key,
                    token)
                .ConfigureAwait(false)
            ?? throw GraphRelationalMutationRows.Invariant("The replacement has no actual current owner.");

        var same = await GraphRelationalMutationRows
            .SamePhysicalAsync(store, previous, current, token)
            .ConfigureAwait(false);

        if (!same)
        {
            _ = await RemoveAsync(
                    store,
                    new GraphEdgeRemoveRequest<TGraphKey, TNodeKey, TEdgeKey>(binding, old.Key, default),
                    token)
                .ConfigureAwait(false);
        }

        return new GraphExchangeReceipt<TGraphKey, TNodeKey, TEdgeKey>(
            same
                ? GraphChangeOutcome.Unchanged
                : GraphChangeOutcome.Changed,
            added.Outcome,
            old,
            added.Edge);
    }
}
