namespace Doka.EntityFrameworkCore.Graph;

internal sealed record GraphEdgeExchangeRequest<TGraphKey, TNodeKey, TEdgeKey>(
    GraphEdgeRemoveRequest<TGraphKey, TNodeKey, TEdgeKey> Previous,
    GraphValue<TEdgeKey> ReplacementKey,
    EdgeInput<TNodeKey> Structure
)
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull;
