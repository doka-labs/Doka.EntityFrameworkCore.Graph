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
    ) => _writer.ReadVersionAsync(cancellationToken);
}
