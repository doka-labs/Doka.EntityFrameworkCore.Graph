namespace Doka.EntityFrameworkCore.Graph;

public sealed partial class GraphEdgeDataWriter<TGraphKey, TNodeKey, TEdgeKey, TData>
{
    /// <summary>Requires the complete instance version before any typed writer terminal.</summary>
    /// <param name="version">The explicitly read or imported instance proof.</param>
    /// <returns>A new immutable typed writer carrying the precondition.</returns>
    public GraphEdgeDataWriter<TGraphKey, TNodeKey, TEdgeKey, TData> IfVersion(
        GraphInstanceVersion<TGraphKey> version
    ) => _writer
        .IfVersion(version)
        .WithData(Mapping);

    /// <summary>Reads the current complete instance proof without projecting payload values.</summary>
    /// <param name="cancellationToken">The original Host cancellation signal.</param>
    /// <returns>An owned instance proof from the same writer binding.</returns>
    public Task<GraphInstanceVersion<TGraphKey>> ReadVersionAsync(
        CancellationToken cancellationToken
    ) =>
        _writer.ReadVersionAsync(cancellationToken);
}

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
