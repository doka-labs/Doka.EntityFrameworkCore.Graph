namespace Doka.EntityFrameworkCore.Graph;

// WHY: TEdgeKey binds the request to its graph's key types; the executors take it with all three key types.
// ReSharper disable UnusedTypeParameter
internal sealed record GraphNodeRequest<TGraphKey, TNodeKey, TEdgeKey>(
    GraphMutationBinding<TGraphKey> Binding,
    TNodeKey Key,
    GraphNodeMutationOperation Operation,
    Func<CancellationToken, Task>? HostChange
)
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    /// <summary>Gets the node key carrier, created once for every engine call of this request.</summary>
    internal GraphSourceKey<TNodeKey> KeyCarrier => field ??= GraphSourceKey.Of(Key);
}

// ReSharper restore UnusedTypeParameter

// WHY: TNodeKey and TEdgeKey bind the request to its graph's key types; the executors take it with all three
// key types.
// ReSharper disable UnusedTypeParameter
internal sealed record GraphInstanceRequest<TGraphKey, TNodeKey, TEdgeKey>(
    GraphMutationBinding<TGraphKey> Binding,
    GraphInstanceMutationOperation Operation,
    Func<CancellationToken, Task>? HostChange
)
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull;

// ReSharper restore UnusedTypeParameter

internal interface IGraphLifecycleExecutor
{
    Task<GraphChangeReceipt> ChangeNodeDataAsync<TGraphKey, TNodeKey, TEdgeKey, TData>(
        GraphNodeDataChangeRequest<TGraphKey, TNodeKey, TEdgeKey, TData> request,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull;

    GraphSupport InspectNodeSupport<TGraphKey, TNodeKey, TEdgeKey>(
        GraphMutationBinding<TGraphKey> binding,
        GraphNodeMutationOperation operation,
        string? dataName,
        Type? dataType
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull;

    Task<GraphNodeAddReceipt<TGraphKey, TNodeKey>> EnsureNodeAsync<TGraphKey, TNodeKey, TEdgeKey>(
        GraphNodeRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull;

    Task<GraphNodeAddReceipt<TGraphKey, TNodeKey>> EnsureNodeAsync<TGraphKey, TNodeKey, TEdgeKey, TData>(
        GraphNodeRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        GraphData<TData> mapping,
        TData values,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull;

    Task<GraphNodeRemoveReceipt<TGraphKey, TNodeKey>> RemoveNodeAsync<TGraphKey, TNodeKey, TEdgeKey>(
        GraphNodeRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull;

    GraphSupport InspectInstanceSupport<TGraphKey, TNodeKey, TEdgeKey>(
        GraphMutationBinding<TGraphKey> binding,
        GraphInstanceMutationOperation operation
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull;

    Task<GraphRemoveBatchReceipt> ClearEdgesAsync<TGraphKey, TNodeKey, TEdgeKey>(
        GraphInstanceRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull;

    Task<GraphInstanceEndReceipt<TGraphKey>> EndInstanceAsync<TGraphKey, TNodeKey, TEdgeKey>(
        GraphInstanceRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull;
}

internal sealed record GraphNodeDataChangeRequest<TGraphKey, TNodeKey, TEdgeKey, TData>(
    GraphNodeRequest<TGraphKey, TNodeKey, TEdgeKey> Operation,
    GraphData<TData> Mapping,
    TData Values,
    Func<GraphDataChanges<TData>, GraphDataChanges<TData>>? Changes
)
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull;
