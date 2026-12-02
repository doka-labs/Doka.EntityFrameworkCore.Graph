namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Retains an explicitly supplied typed claim, including nullable scalar null and CLR defaults.</summary>
internal sealed record GraphEdgeDataAddRequest<TGraphKey, TNodeKey, TEdgeKey, TData>(
    GraphEdgeAddRequest<TGraphKey, TNodeKey, TEdgeKey> Operation,
    GraphData<TData> Mapping,
    TData Values
)
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull;
