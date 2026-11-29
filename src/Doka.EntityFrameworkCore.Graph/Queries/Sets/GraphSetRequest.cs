namespace Doka.EntityFrameworkCore.Graph;

internal enum GraphSetKind { Nodes, Edges, Reachable, ReachableConnections, Connections, Neighbors, OrientedEdges }

internal sealed class GraphSetRequest<TGraphKey, TNodeKey, TEdgeKey> : GraphReadRequest<TGraphKey, TNodeKey, TEdgeKey>
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    internal GraphSetRequest(
        GraphExecutionBinding<TGraphKey> binding,
        GraphSetKind kind,
        IReadOnlyList<TNodeKey> anchors,
        LambdaExpression? anchorPredicate,
        bool includeAnchor,
        bool explicitStructural,
        IReadOnlyList<LambdaExpression> nodePredicates,
        IReadOnlyList<LambdaExpression> edgePredicates,
        IReadOnlyList<GraphTraversalDataPredicate> nodeDataPredicates,
        IReadOnlyList<GraphTraversalDataPredicate> edgeDataPredicates,
        GraphTraversalDirection direction = GraphTraversalDirection.Forward,
        DateTime? asOfUtc = null,
        bool commonExistential = false
    ) : base(
        binding,
        explicitStructural,
        nodePredicates,
        edgePredicates,
        nodeDataPredicates,
        edgeDataPredicates,
        direction,
        asOfUtc)
    {
        Kind = kind;

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        Anchors = Array.AsReadOnly(anchors.ToArray());
        AnchorPredicate = anchorPredicate;
        IncludeAnchor = includeAnchor;
        CommonExistential = commonExistential;
    }

    internal GraphSetKind Kind { get; }
    internal IReadOnlyList<TNodeKey> Anchors { get; }
    internal LambdaExpression? AnchorPredicate { get; }
    internal bool IncludeAnchor { get; }
    internal bool CommonExistential { get; }
}

/// <summary>Identifies the exact or exploratory set terminal being qualified.</summary>
[PublicAPI]
public enum SetQueryOperation
{
    /// <summary>Complete list materialization.</summary>
    List,

    /// <summary>Streaming under one owned read lifetime.</summary>
    Stream,

    /// <summary>Exact existence.</summary>
    Any,

    /// <summary>Explicit exact counting.</summary>
    Count,

    /// <summary>Exact offset or seek paging.</summary>
    Page,

    /// <summary>Explicit exploration with qualified partial output.</summary>
    Explore,

    /// <summary>Exploratory paging.</summary>
    ExplorePage,
}

/// <summary>Combines a reached node and proof of a qualifying direct connection to its anchor.</summary>
/// <typeparam name="TGraphKey">The graph-instance key.</typeparam>
/// <typeparam name="TNodeKey">The complete node key.</typeparam>
/// <param name="Node">The reached node.</param>
/// <param name="IsDirect">Whether a qualifying direct edge exists in the requested direction.</param>
[PublicAPI]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public readonly record struct GraphConnection<TGraphKey, TNodeKey>(
    NodeReference<TGraphKey, TNodeKey> Node,
    bool IsDirect
)
    where TGraphKey : notnull
    where TNodeKey : notnull;

/// <summary>Retains the origin and destination of one reachable pair.</summary>
/// <typeparam name="TGraphKey">The graph-instance key.</typeparam>
/// <typeparam name="TNodeKey">The complete node key.</typeparam>
/// <param name="Source">The source of the reachable pair.</param>
/// <param name="Target">The target of the reachable pair.</param>
/// <param name="IsDirect">Whether a qualifying direct edge also connects this pair.</param>
[PublicAPI]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public readonly record struct GraphConnectionPair<TGraphKey, TNodeKey>(
    NodeReference<TGraphKey, TNodeKey> Source,
    NodeReference<TGraphKey, TNodeKey> Target,
    bool IsDirect
)
    where TGraphKey : notnull
    where TNodeKey : notnull;
