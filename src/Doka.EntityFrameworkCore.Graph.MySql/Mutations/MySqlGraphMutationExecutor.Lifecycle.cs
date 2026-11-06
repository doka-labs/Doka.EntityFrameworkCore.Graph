namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphMutationExecutor : IGraphLifecycleExecutor
{
    public Task<GraphChangeReceipt> ChangeNodeDataAsync<TGraphKey, TNodeKey, TEdgeKey, TData>(
        GraphNodeDataChangeRequest<TGraphKey, TNodeKey, TEdgeKey, TData> request,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull =>
        MySqlGraphNodeWriter.ChangeDataAsync(request, cancellationToken);

    public GraphSupport InspectNodeSupport<TGraphKey, TNodeKey, TEdgeKey>(
        GraphMutationBinding<TGraphKey> binding,
        GraphNodeMutationOperation operation,
        string? dataName,
        Type? dataType
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull =>
        MySqlGraphNodeWriter.Inspect<TGraphKey, TNodeKey, TEdgeKey>(binding, operation, dataName, dataType);

    public Task<GraphNodeAddReceipt<TGraphKey, TNodeKey>> EnsureNodeAsync<TGraphKey, TNodeKey, TEdgeKey>(
        GraphNodeRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull =>
        MySqlGraphNodeWriter.EnsureAsync(request, null, cancellationToken);

    public Task<GraphNodeAddReceipt<TGraphKey, TNodeKey>> EnsureNodeAsync<TGraphKey, TNodeKey, TEdgeKey, TData>(
        GraphNodeRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        GraphData<TData> mapping,
        TData values,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull =>
        MySqlGraphNodeWriter.EnsureAsync(
            request,
            new GraphMutationValues.Input<TData>(mapping, values),
            cancellationToken);

    public Task<GraphNodeRemoveReceipt<TGraphKey, TNodeKey>> RemoveNodeAsync<TGraphKey, TNodeKey, TEdgeKey>(
        GraphNodeRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull =>
        MySqlGraphNodeWriter.RemoveAsync(request, cancellationToken);

    public GraphSupport InspectInstanceSupport<TGraphKey, TNodeKey, TEdgeKey>(
        GraphMutationBinding<TGraphKey> binding,
        GraphInstanceMutationOperation operation
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull =>
        MySqlGraphInstanceWriter.Inspect<TGraphKey, TNodeKey, TEdgeKey>(binding, operation);

    public Task<GraphRemoveBatchReceipt> ClearEdgesAsync<TGraphKey, TNodeKey, TEdgeKey>(
        GraphInstanceRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull =>
        MySqlGraphInstanceWriter.ClearAsync(request, cancellationToken);

    public Task<GraphInstanceEndReceipt<TGraphKey>> EndInstanceAsync<TGraphKey, TNodeKey, TEdgeKey>(
        GraphInstanceRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull =>
        MySqlGraphInstanceWriter.EndAsync(request, cancellationToken);
}
