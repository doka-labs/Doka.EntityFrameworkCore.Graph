namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Captures the actual read binding and admission without requiring pair operands.</summary>

// WHY: TNodeKey and TEdgeKey bind the request to its graph's key types for the derived structural and set
// requests and the read executors.
// ReSharper disable UnusedTypeParameter
internal class GraphReadRequest<TGraphKey, TNodeKey, TEdgeKey>
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull

// ReSharper restore UnusedTypeParameter
{
    internal GraphReadRequest(
        GraphExecutionBinding<TGraphKey> binding,
        bool explicitStructural,
        IReadOnlyList<LambdaExpression> nodePredicates,
        IReadOnlyList<LambdaExpression> edgePredicates,
        IReadOnlyList<GraphTraversalDataPredicate> nodeDataPredicates,
        IReadOnlyList<GraphTraversalDataPredicate> edgeDataPredicates,
        GraphTraversalDirection direction = GraphTraversalDirection.Forward,
        DateTime? asOfUtc = null
    )
    {
        if (direction is not (GraphTraversalDirection.Forward or GraphTraversalDirection.Reverse))
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.InvalidRequest,
                "A graph read requires a valid traversal direction.");
        }

        if (asOfUtc is { Kind: not DateTimeKind.Utc }
            || (explicitStructural && asOfUtc is not null))
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.InvalidRequest,
                "A temporal view requires one already interpreted UTC instant and no structural reset.");
        }

        Binding = binding;
        ExplicitStructural = explicitStructural;
        AsOfUtc = asOfUtc;
        Direction = direction;
        NodePredicates = Snapshot(nodePredicates);
        EdgePredicates = Snapshot(edgePredicates);
        NodeDataPredicates = Snapshot(nodeDataPredicates);
        EdgeDataPredicates = Snapshot(edgeDataPredicates);
    }

    internal GraphExecutionBinding<TGraphKey> Binding { get; }
    internal bool ExplicitStructural { get; }
    internal DateTime? AsOfUtc { get; }
    internal GraphTraversalDirection Direction { get; }
    internal IReadOnlyList<LambdaExpression> NodePredicates { get; }
    internal IReadOnlyList<LambdaExpression> EdgePredicates { get; }
    internal IReadOnlyList<GraphTraversalDataPredicate> NodeDataPredicates { get; }
    internal IReadOnlyList<GraphTraversalDataPredicate> EdgeDataPredicates { get; }
    internal virtual bool MembershipOnly => false;

    /// <summary>Gets whether only the mapped structural membership rules apply to this traversal.</summary>
    internal bool IsUnfilteredStatic => AsOfUtc is null
        && NodePredicates.Count == 0
        && NodeDataPredicates.Count == 0
        && EdgePredicates.Count == 0
        && EdgeDataPredicates.Count == 0;

    private static IReadOnlyList<T> Snapshot<T>(
        IReadOnlyList<T> values
    ) => values.Count == 0
        ? Array.Empty<T>()

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        : Array.AsReadOnly(values.ToArray());
}
