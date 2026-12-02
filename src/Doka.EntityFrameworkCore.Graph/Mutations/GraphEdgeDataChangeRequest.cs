namespace Doka.EntityFrameworkCore.Graph;

internal sealed record GraphEdgeDataChangeRequest<TGraphKey, TNodeKey, TEdgeKey, TData>(
    GraphEdgeRemoveRequest<TGraphKey, TNodeKey, TEdgeKey> Operation,
    GraphData<TData> Mapping,
    TData Values,
    Func<GraphDataChanges<TData>, GraphDataChanges<TData>>? Changes
)
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull;
