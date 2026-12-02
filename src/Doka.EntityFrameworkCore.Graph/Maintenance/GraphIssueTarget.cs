namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Identifies a reported issue using the graph's complete typed reference domain.</summary>
/// <typeparam name="TGraphKey">The complete graph-instance key type.</typeparam>
/// <typeparam name="TNodeKey">The canonical node-key type.</typeparam>
/// <typeparam name="TEdgeKey">The logical edge-key type.</typeparam>
/// <remarks>A malformed row without a valid finer address is reported at instance scope.</remarks>
[PublicAPI]
public abstract record GraphIssueTarget<TGraphKey, TNodeKey, TEdgeKey>
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    private GraphIssueTarget() { }

    /// <summary>Targets the complete graph instance.</summary>
    /// <param name="Reference">The bound instance reference.</param>
    [PublicAPI]
    public sealed record Instance(GraphReference<TGraphKey> Reference)
        : GraphIssueTarget<TGraphKey, TNodeKey, TEdgeKey>;

    /// <summary>Targets one valid node address in the graph.</summary>
    /// <param name="Reference">The bound node reference.</param>
    [PublicAPI]
    public sealed record Node(NodeReference<TGraphKey, TNodeKey> Reference)
        : GraphIssueTarget<TGraphKey, TNodeKey, TEdgeKey>;

    /// <summary>Targets one valid logical original-edge address.</summary>
    /// <param name="Reference">The bound original-edge reference.</param>
    [PublicAPI]
    public sealed record Edge(EdgeReference<TGraphKey, TNodeKey, TEdgeKey> Reference)
        : GraphIssueTarget<TGraphKey, TNodeKey, TEdgeKey>;
}
