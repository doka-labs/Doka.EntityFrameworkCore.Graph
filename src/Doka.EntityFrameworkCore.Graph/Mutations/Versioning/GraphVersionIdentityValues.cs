namespace Doka.EntityFrameworkCore.Graph;

internal sealed record GraphVersionIdentityValues<TGraphKey, TNodeKey, TEdgeKey>(
    GraphReference<TGraphKey> Graph,
    GraphValue<TNodeKey> Node,
    GraphValue<TEdgeKey> Edge
)
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull;
