namespace Doka.EntityFrameworkCore.Graph;

/// <summary>An owned optimistic proof for one complete original-edge address and incarnation.</summary>
/// <typeparam name="TGraphKey">The graph-instance key type.</typeparam>
/// <typeparam name="TNodeKey">The canonical endpoint-key type.</typeparam>
/// <typeparam name="TEdgeKey">The logical edge-key type.</typeparam>
[PublicAPI]
public sealed class GraphEdgeVersion<TGraphKey, TNodeKey, TEdgeKey>
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    internal GraphEdgeVersion(
        GraphVersionState state,
        GraphReference<TGraphKey> graph,
        TEdgeKey key
    )
    {
        State = state;
        Graph = graph;
        EdgeKey = key;
    }

    internal GraphVersionState State { get; }

    /// <summary>Gets the complete graph identity carried by this proof.</summary>
    public GraphReference<TGraphKey> Graph { get; }

    /// <summary>Gets the canonical logical edge identity carried by this proof.</summary>
    public TEdgeKey EdgeKey { get; }

    /// <summary>Exports a new owned UTF-8 JSON buffer without retaining Host state.</summary>
    /// <returns>The versioned closed scalar transport representation.</returns>
    public byte[] Export() => GraphVersionTransport.Export(State);
}
