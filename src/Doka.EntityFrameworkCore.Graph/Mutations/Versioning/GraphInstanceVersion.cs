namespace Doka.EntityFrameworkCore.Graph;

/// <summary>An owned optimistic proof for one complete graph-instance incarnation.</summary>
/// <typeparam name="TGraphKey">The graph-instance key type.</typeparam>
[PublicAPI]
public sealed class GraphInstanceVersion<TGraphKey>
    where TGraphKey : notnull
{
    internal GraphInstanceVersion(
        GraphVersionState state,
        GraphReference<TGraphKey> graph
    )
    {
        State = state;
        Graph = graph;
    }

    internal GraphVersionState State { get; }

    /// <summary>Gets the complete graph identity carried by this proof.</summary>
    public GraphReference<TGraphKey> Graph { get; }

    /// <summary>Exports a new owned UTF-8 JSON buffer without retaining Host state.</summary>
    /// <returns>The versioned closed scalar transport representation.</returns>
    public byte[] Export() => GraphVersionTransport.Export(State);
}
