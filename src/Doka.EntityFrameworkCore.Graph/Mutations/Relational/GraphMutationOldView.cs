namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Shares the exact beginning-fact selection consumed by both native delta adapters.</summary>
internal static class GraphMutationOldView
{
    /// <summary>Requires the same full admitted initial seed population as one-hop fact capture.</summary>
    internal static bool CanReconstruct<TGraphKey, TNodeKey, TEdgeKey>(
        GraphReachabilityDeltaRequest<TGraphKey, TNodeKey> delta,
        GraphSetRequest<TGraphKey, TNodeKey, TEdgeKey> selection
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull => delta.SourcePredicate is null
        && selection.Kind is GraphSetKind.Connections
        && selection.Anchors.Count == 0
        && selection.NodePredicates.Count == 0
        && selection.EdgePredicates.Count == 0
        && selection.NodeDataPredicates.Count == 0
        && selection.EdgeDataPredicates.Count == 0;

    /// <summary>Uses the changed-origin proof only for complete, unrestricted positive paths.</summary>

    // WHY: Isolated nodes also contribute to reflexive deltas. Keep explicit comparison strategies
    // and count-limited searches on their original accounting paths.
    internal static bool CanRestrictOrigins<TGraphKey, TNodeKey, TEdgeKey>(
        GraphReachabilityDeltaRequest<TGraphKey, TNodeKey> delta,
        GraphSetRequest<TGraphKey, TNodeKey, TEdgeKey> selection,
        GraphExecutionScope execution
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull => !selection.IncludeAnchor
        && delta.Binding.Options.Algorithms?.MutationComparison is null
        && delta.Options is not { MaxExaminedTransitions: not null } and not { MaxRetainedSearchStates: not null }
        && execution.Observations is null
        && execution.RemainingTransitions is null
        && execution.RemainingRetainedRecords is null
        && CanReconstruct(delta, selection);

    /// <summary>Captures admitted old nodes or one-hop transitions without computing transitive pairs.</summary>
    internal static GraphSetRequest<TGraphKey, TNodeKey, TEdgeKey> Facts<TGraphKey, TNodeKey, TEdgeKey>(
        GraphSetRequest<TGraphKey, TNodeKey, TEdgeKey> selected,
        bool steps
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        Expression<Func<NodeReference<TGraphKey, TNodeKey>, bool>> all = _ => true;

        // WHY: Oriented one-hop capture starts only at admitted old nodes. Scanning all physical
        // originals could reject an unrelated dangling edge that the exact pair reference never visits.
        return new GraphSetRequest<TGraphKey, TNodeKey, TEdgeKey>(
            selected.Binding,
            steps
                ? GraphSetKind.OrientedEdges
                : GraphSetKind.Nodes,
            [],
            steps
                ? all
                : selected.AnchorPredicate,
            true,
            selected.ExplicitStructural,
            selected.NodePredicates,
            selected.EdgePredicates,
            selected.NodeDataPredicates,
            selected.EdgeDataPredicates,
            selected.Direction,
            selected.AsOfUtc);
    }
}
