namespace Doka.EntityFrameworkCore.Graph;

public sealed partial class GraphEdgeDataMutation<TGraphKey, TNodeKey, TEdgeKey, TData>
{
    /// <summary>Requires the addressed edge's current version and incarnation before its typed data terminal.</summary>
    /// <param name="version">The explicitly read or imported edge proof.</param>
    /// <returns>A new immutable typed description carrying the complete precondition.</returns>
    public GraphEdgeDataMutation<TGraphKey, TNodeKey, TEdgeKey, TData> IfVersion(
        GraphEdgeVersion<TGraphKey, TNodeKey, TEdgeKey> version
    ) => _edge
        .IfVersion(version)
        .WithData(_mapping);

    /// <summary>Reads the actual addressed edge proof independently of payload projection.</summary>
    /// <param name="cancellationToken">The original Host cancellation signal.</param>
    /// <returns>The same owned edge proof as the structural addressed facade.</returns>
    public Task<GraphEdgeVersion<TGraphKey, TNodeKey, TEdgeKey>> ReadVersionAsync(
        CancellationToken cancellationToken
    ) => _edge.ReadVersionAsync(cancellationToken);
}
