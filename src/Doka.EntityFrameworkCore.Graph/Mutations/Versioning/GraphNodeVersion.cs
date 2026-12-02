namespace Doka.EntityFrameworkCore.Graph;

/// <summary>An owned optimistic proof for one complete node address and incarnation.</summary>
/// <typeparam name="TGraphKey">The graph-instance key type.</typeparam>
/// <typeparam name="TNodeKey">The canonical node-key type.</typeparam>
[PublicAPI]
public sealed class GraphNodeVersion<TGraphKey, TNodeKey>
    where TGraphKey : notnull
    where TNodeKey : notnull
{
    internal GraphNodeVersion(
        GraphVersionState state,
        GraphReference<TGraphKey> graph,
        TNodeKey key
    )
    {
        State = state;
        Graph = graph;
        NodeKey = key;
    }

    internal GraphVersionState State { get; }

    /// <summary>Gets the complete graph identity carried by this proof.</summary>
    public GraphReference<TGraphKey> Graph { get; }

    /// <summary>Gets the canonical node identity carried by this proof.</summary>
    public TNodeKey NodeKey { get; }

    /// <summary>Exports a new owned UTF-8 JSON buffer without retaining Host state.</summary>
    /// <returns>The versioned closed scalar transport representation.</returns>
    public byte[] Export() => GraphVersionTransport.Export(State);
}
