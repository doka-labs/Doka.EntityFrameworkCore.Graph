namespace Doka.EntityFrameworkCore.Graph;

internal sealed record GraphNodeDataChangeRequest<TGraphKey, TNodeKey, TEdgeKey, TData>(
    GraphNodeRequest<TGraphKey, TNodeKey, TEdgeKey> Operation,
    GraphData<TData> Mapping,
    TData Values,
    Func<GraphDataChanges<TData>, GraphDataChanges<TData>>? Changes
)
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull;
