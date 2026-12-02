namespace Doka.EntityFrameworkCore.Graph;

public sealed partial class GraphNodeDataMutation<TGraphKey, TNodeKey, TEdgeKey, TData>
{
    /// <summary>Requires the addressed node's current version and incarnation before its typed data terminal.</summary>
    /// <param name="version">The explicitly read or imported node proof.</param>
    /// <returns>A new immutable typed description carrying the complete precondition.</returns>
    public GraphNodeDataMutation<TGraphKey, TNodeKey, TEdgeKey, TData> IfVersion(
        GraphNodeVersion<TGraphKey, TNodeKey> version
    ) => _node
        .IfVersion(version)
        .WithData(_mapping);

    /// <summary>Reads the actual addressed node proof independently of payload projection.</summary>
    /// <param name="cancellationToken">The original Host cancellation signal.</param>
    /// <returns>The same owned node proof as the structural addressed facade.</returns>
    public Task<GraphNodeVersion<TGraphKey, TNodeKey>> ReadVersionAsync(
        CancellationToken cancellationToken
    ) => _node.ReadVersionAsync(cancellationToken);
}
