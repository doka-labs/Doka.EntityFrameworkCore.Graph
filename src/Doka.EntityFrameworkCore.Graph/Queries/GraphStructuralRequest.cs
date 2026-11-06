namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Names only structural terminals implemented by the current execution boundary.</summary>
internal enum GraphStructuralOperation { ContainsNode, Reachability, FindPath, ShortestPath }

/// <summary>Retains an explicit mapped host-data admission predicate without compiling it in process.</summary>
internal sealed record GraphTraversalDataPredicate(
    Type EntityType,
    LambdaExpression Predicate
);

/// <summary>Captures required pair operands separately from the shared graph read description.</summary>
internal sealed class GraphStructuralRequest<TGraphKey, TNodeKey, TEdgeKey>
    : GraphReadRequest<TGraphKey, TNodeKey, TEdgeKey>
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    internal GraphStructuralRequest(
        GraphExecutionBinding<TGraphKey> binding,
        GraphStructuralOperation operation,
        TNodeKey source,
        TNodeKey target,
        bool exploratory,
        bool explicitStructural,
        IReadOnlyList<LambdaExpression> nodePredicates,
        IReadOnlyList<LambdaExpression> edgePredicates,
        IReadOnlyList<GraphTraversalDataPredicate> nodeDataPredicates,
        IReadOnlyList<GraphTraversalDataPredicate> edgeDataPredicates,
        GraphTraversalDirection direction = GraphTraversalDirection.Forward,
        DateTime? asOfUtc = null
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
        ArgumentNullException.ThrowIfNull(source);

        if (!Enum.IsDefined(operation)
            || (exploratory && operation is GraphStructuralOperation.ContainsNode))
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.InvalidRequest,
                "The structural request has an invalid operation or completion mode.");
        }

        if (operation is not GraphStructuralOperation.ContainsNode)
        {
            ArgumentNullException.ThrowIfNull(target);
        }

        Operation = operation;
        Source = source;
        Target = target;
        Exploratory = exploratory;
    }

    internal GraphStructuralOperation Operation { get; }
    internal TNodeKey Source { get; }
    internal TNodeKey Target { get; }
    internal bool RequiresTarget => Operation is not GraphStructuralOperation.ContainsNode;
    internal bool Exploratory { get; }
    internal override bool MembershipOnly => Operation is GraphStructuralOperation.ContainsNode;
}
