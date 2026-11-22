namespace Doka.Graph;

/// <summary>Describes one traversal step while retaining the original edge identity and stored orientation.</summary>
/// <typeparam name="TGraphKey">The complete graph-instance key.</typeparam>
/// <typeparam name="TNodeKey">The complete node key.</typeparam>
/// <typeparam name="TEdgeKey">The complete original edge key.</typeparam>
[PublicAPI]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public readonly struct GraphStep<TGraphKey, TNodeKey, TEdgeKey>
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    /// <summary>Creates a traversal view while retaining the original stored edge.</summary>
    internal GraphStep(
        EdgeReference<TGraphKey, TNodeKey, TEdgeKey> edge,
        bool isReversed
    )
    {
        edge.EnsureValid();
        Edge = edge;
        IsReversed = isReversed;
    }

    /// <summary>Creates one owned result step from canonical endpoint and original-edge facts.</summary>
    internal GraphStep(
        GraphReference<TGraphKey> graph,
        TNodeKey from,
        TNodeKey to,
        TEdgeKey edgeKey,
        EdgeKind kind,
        bool isReversed
    )
    {
        // WHY: Derive endpoint views from one edge instead of repeating graph and node keys in every result hop.
        Edge = new EdgeReference<TGraphKey, TNodeKey, TEdgeKey>(
            graph,
            edgeKey,
            isReversed
                ? to
                : from,
            isReversed
                ? from
                : to,
            kind);

        IsReversed = isReversed;
    }

    /// <summary>Gets the canonical node from which this step departs.</summary>
    public NodeReference<TGraphKey, TNodeKey> From => new(
        Edge.Graph,
        IsReversed
            ? Edge.Target
            : Edge.Source);

    /// <summary>Gets the canonical node at which this step arrives.</summary>
    public NodeReference<TGraphKey, TNodeKey> To => new(
        Edge.Graph,
        IsReversed
            ? Edge.Source
            : Edge.Target);

    /// <summary>Gets the original stored edge, including its original endpoints and identity.</summary>
    public EdgeReference<TGraphKey, TNodeKey, TEdgeKey> Edge { get; }

    /// <summary>Gets whether traversal opposes the edge's original stored endpoint order.</summary>
    public bool IsReversed { get; }
}
