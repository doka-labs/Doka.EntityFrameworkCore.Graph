namespace Doka.EntityFrameworkCore.Graph;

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
