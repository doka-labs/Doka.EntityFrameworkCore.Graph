namespace Doka.EntityFrameworkCore.Graph;

internal abstract partial class GraphRelationalMutationExecutor
{
    protected override Task<GraphEdgeAddReceipt<TGraphKey, TNodeKey, TEdgeKey>> ExecuteAddCoreAsync<TGraphKey, TNodeKey,
        TEdgeKey>(
        GraphEdgeAddRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        CancellationToken cancellationToken
    ) => RunAsync(
        request.Binding,
        (store, callbackCancellationToken) => EnsureAsync(store, request, null, callbackCancellationToken),
        cancellationToken);

    protected override Task<GraphEdgeAddReceipt<TGraphKey, TNodeKey, TEdgeKey>> ExecuteAddCoreAsync<TGraphKey, TNodeKey,
        TEdgeKey, TData>(
        GraphEdgeDataAddRequest<TGraphKey, TNodeKey, TEdgeKey, TData> request,
        CancellationToken cancellationToken
    ) => RunAsync(
        request.Operation.Binding,
        (store, callbackCancellationToken) => EnsureAsync(
            store,
            request.Operation,
            new GraphMutationValues.Input<TData>(request.Mapping, request.Values),
            callbackCancellationToken),
        cancellationToken);

    protected override Task<GraphEdgeRemoveReceipt<TGraphKey, TNodeKey, TEdgeKey>> ExecuteRemoveCoreAsync<TGraphKey,
        TNodeKey, TEdgeKey>(
        GraphEdgeRemoveRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        CancellationToken cancellationToken
    ) => RunAsync(
        request.Binding,
        (store, callbackCancellationToken) => RemoveAsync(store, request, callbackCancellationToken),
        cancellationToken);

    protected override Task<EdgeReference<TGraphKey, TNodeKey, TEdgeKey>> ExecuteCreateCoreAsync<TGraphKey, TNodeKey,
        TEdgeKey>(
        GraphEdgeCreateRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        CancellationToken cancellationToken
    ) => RunAsync(
        request.Binding,
        (store, callbackCancellationToken) => CreateAsync(store, request, null, callbackCancellationToken),
        cancellationToken);

    protected override Task<EdgeReference<TGraphKey, TNodeKey, TEdgeKey>> ExecuteCreateCoreAsync<TGraphKey, TNodeKey,
        TEdgeKey, TData>(
        GraphEdgeCreateRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        GraphData<TData> mapping,
        TData values,
        CancellationToken cancellationToken
    ) => RunAsync(
        request.Binding,
        (store, callbackCancellationToken) => CreateAsync(
            store,
            request,
            new GraphMutationValues.Input<TData>(mapping, values),
            callbackCancellationToken),
        cancellationToken);
}
