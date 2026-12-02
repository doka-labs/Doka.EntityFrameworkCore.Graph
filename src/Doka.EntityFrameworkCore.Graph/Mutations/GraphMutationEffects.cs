namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Hands explicitly requested effects to the group's consume callback.</summary>
/// <typeparam name="TGraphKey">The complete graph key.</typeparam>
/// <typeparam name="TNodeKey">The complete node key.</typeparam>
/// <typeparam name="TEdgeKey">The complete edge key.</typeparam>
[PublicAPI]
public sealed class GraphMutationEffects<TGraphKey, TNodeKey, TEdgeKey>
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    internal GraphMutationEffects(
        GraphGroupReceipt receipt,
        GraphReachabilityDelta<TGraphKey, TNodeKey>? reachability,
        GraphEffectSet<GraphDirectEdgeChange<TGraphKey, TNodeKey, TEdgeKey>>? directEdges
    )
    {
        Receipt = receipt;
        Reachability = reachability;
        DirectEdges = directEdges;
    }

    /// <summary>Gets the operation receipt independently of optional effect sets.</summary>
    public GraphGroupReceipt Receipt { get; }

    /// <summary>Gets requested exact net reachability, or null when omitted.</summary>
    public GraphReachabilityDelta<TGraphKey, TNodeKey>? Reachability { get; }

    /// <summary>Gets requested direct edge changes, or null when omitted.</summary>
    public GraphEffectSet<GraphDirectEdgeChange<TGraphKey, TNodeKey, TEdgeKey>>? DirectEdges { get; }
}
