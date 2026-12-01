namespace Doka.EntityFrameworkCore.Graph;

internal sealed record GraphCostChangeRequest<TGraphKey, TNodeKey, TEdgeKey, TCost>(
    GraphEdgeRemoveRequest<TGraphKey, TNodeKey, TEdgeKey> Operation,
    string Name,
    bool Signed,
    TCost Value
)
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
    where TCost : struct;
