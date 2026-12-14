namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Contains owned copies of a mutation group's requested effects.</summary>
/// <typeparam name="TGraphKey">The complete graph key.</typeparam>
/// <typeparam name="TNodeKey">The complete node key.</typeparam>
/// <typeparam name="TEdgeKey">The complete edge key.</typeparam>
/// <remarks>
/// The copies survive the callback. They describe the effects at that boundary, even if the Host later rolls back.
/// A requested set without changes is empty. An omitted set is null.
/// </remarks>
[PublicAPI]
public sealed class GraphMutationSnapshot<TGraphKey, TNodeKey, TEdgeKey>
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    internal GraphMutationSnapshot(
        GraphGroupReceipt receipt,
        IReadOnlyList<GraphReachabilityChange<TGraphKey, TNodeKey>>? added,
        IReadOnlyList<GraphReachabilityChange<TGraphKey, TNodeKey>>? removed,
        IReadOnlyList<GraphDirectEdgeChange<TGraphKey, TNodeKey, TEdgeKey>>? directEdges
    )
    {
        Receipt = receipt;
        Added = added;
        Removed = removed;
        DirectEdges = directEdges;
    }

    /// <summary>Gets the operation receipt.</summary>
    public GraphGroupReceipt Receipt { get; }

    /// <summary>Gets gained pairs, or null when reachability was omitted.</summary>
    public IReadOnlyList<GraphReachabilityChange<TGraphKey, TNodeKey>>? Added { get; }

    /// <summary>Gets lost pairs, or null when reachability was omitted.</summary>
    public IReadOnlyList<GraphReachabilityChange<TGraphKey, TNodeKey>>? Removed { get; }

    /// <summary>Gets direct edge changes in operation order, or null when omitted.</summary>
    public IReadOnlyList<GraphDirectEdgeChange<TGraphKey, TNodeKey, TEdgeKey>>? DirectEdges { get; }
}
