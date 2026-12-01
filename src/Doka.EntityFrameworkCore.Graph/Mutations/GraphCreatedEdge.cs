namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Associates one caller correlation with its exact native returned edge reference.</summary>
/// <typeparam name="TGraphKey">The graph-instance key.</typeparam>
/// <typeparam name="TNodeKey">The node key.</typeparam>
/// <typeparam name="TEdgeKey">The edge key.</typeparam>
/// <typeparam name="TCorrelation">The caller correlation.</typeparam>
/// <param name="Correlation">The caller correlation retained with this input.</param>
/// <param name="Edge">The actual newly created original.</param>
[PublicAPI]
public sealed record GraphCreatedEdge<TGraphKey, TNodeKey, TEdgeKey, TCorrelation>(
    TCorrelation Correlation,
    EdgeReference<TGraphKey, TNodeKey, TEdgeKey> Edge
)
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
    where TCorrelation : notnull;
