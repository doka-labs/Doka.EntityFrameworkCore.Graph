namespace Doka.EntityFrameworkCore.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal abstract partial class GraphRelationalMutationExecutor
{
    protected override Task<GraphExchangeReceipt<TGraphKey, TNodeKey, TEdgeKey>> ExecuteExchangeCoreAsync<TGraphKey,
        TNodeKey, TEdgeKey>(
        GraphEdgeExchangeRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        CancellationToken cancellationToken
    ) => RunAsync(
        request.Previous.Binding,
        (store, callbackCancellationToken) => ExchangeAsync(store, request, null, callbackCancellationToken),
        cancellationToken);

    protected override Task<GraphExchangeReceipt<TGraphKey, TNodeKey, TEdgeKey>> ExecuteExchangeCoreAsync<TGraphKey,
        TNodeKey, TEdgeKey, TData>(
        GraphEdgeExchangeRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        GraphData<TData> mapping,
        TData values,
        CancellationToken cancellationToken
    ) => RunAsync(
        request.Previous.Binding,
        (store, callbackCancellationToken) => ExchangeAsync(
            store,
            request,
            new GraphMutationValues.Input<TData>(mapping, values),
            callbackCancellationToken),
        cancellationToken);

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    private async ValueTask<GraphExchangeReceipt<TGraphKey, TNodeKey, TEdgeKey>> ExchangeAsync<TGraphKey, TNodeKey,
        TEdgeKey>(
        GraphRelationalMutationStore store,
        GraphEdgeExchangeRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        GraphMutationValues.IInput? input,
        CancellationToken cancellationToken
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
                previousRequest.KeyCarrier,
                cancellationToken)
            .ConfigureAwait(false);

        using var previous = await GraphRelationalMutationRows
                .FindAsync(
                    store,
                    previousRequest.Binding.GraphInstance,
                    GraphSourceKind.Edge,
                    previousRequest.KeyCarrier,
                    cancellationToken)
                .ConfigureAwait(false)
            ?? throw new GraphReferenceException(
                GraphReferenceRole.Edge,
                "Atomic replacement requires its addressed predecessor.");

        if (store.Binding.Descriptor.Sources.Any(source => source.OwnerPath == previous.Source.Path))
        {
            // WHY: Replacement creates its new original before removing the old owner's unbounded
            // feature rows. The complete original relation must precede that first insertion.
            await store
                .PrepareDatabaseBeforeImagesAsync(cancellationToken)
                .ConfigureAwait(false);
        }

        var old = await GraphRelationalMutationRows
            .ReferenceAsync<TGraphKey, TNodeKey, TEdgeKey>(store, previousRequest.Binding, previous, cancellationToken)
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
                    cancellationToken)
                .ConfigureAwait(false);
        }
        else
        {
            added = new GraphEdgeAddReceipt<TGraphKey, TNodeKey, TEdgeKey>(
                GraphAddOutcome.Added,
                await CreateAsync(
                        store,
                        new GraphEdgeCreateRequest<TGraphKey, TNodeKey, TEdgeKey>(binding, request.Structure),
                        input,
                        cancellationToken)
                    .ConfigureAwait(false));
        }

        using var current = await GraphRelationalMutationRows
                .FindAsync(
                    store,
                    binding.GraphInstance,
                    GraphSourceKind.Edge,
                    GraphSourceKey.Of(added.Edge.Key),
                    cancellationToken)
                .ConfigureAwait(false)
            ?? throw GraphRelationalMutationRows.Invariant("The replacement has no actual current owner.");

        var same = await GraphRelationalMutationRows
            .SamePhysicalAsync(store, previous, current, cancellationToken)
            .ConfigureAwait(false);

        if (!same)
        {
            _ = await RemoveAsync(
                    store,
                    new GraphEdgeRemoveRequest<TGraphKey, TNodeKey, TEdgeKey>(binding, old.Key, default),
                    cancellationToken)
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
