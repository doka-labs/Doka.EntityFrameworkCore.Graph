namespace Doka.Graph;

internal sealed partial class GraphTraversal<TGraphKey, TNodeKey, TEdgeKey>
{
    /// <summary>Adopts a bidirectional proof; returns the path nodes the result now owns.</summary>
    private static long AcceptProof(
        SearchResult result,
        GraphBidirectionalSearch<TGraphKey, TNodeKey, TEdgeKey>.Outcome proof
    )
    {
        result.Reachability = proof.Found;

        if (result.Kind is not RequestKind.Path)
        {
            return 0;
        }

        result.Path = new GraphPathResult<TGraphKey, TNodeKey, TEdgeKey>(proof.Path);

        return proof.Path?.Count ?? 0;
    }

    /// <summary>Records a completed search that never reached its required target.</summary>
    private static void CompleteUnreached(
        SearchResult result
    )
    {
        if (result.Reachability is not null)
        {
            return;
        }

        result.Reachability = false;

        if (result.Kind is RequestKind.Path)
        {
            result.Path = new GraphPathResult<TGraphKey, TNodeKey, TEdgeKey>(null);
        }
    }

    /// <summary>Answers requests whose operands are inadmissible or equal without starting a search.</summary>
    private bool TryResolveTrivially(
        SearchResult result,
        RequestKind kind,
        bool requiresTarget,
        GraphNodeInspection<TNodeKey> inspectedStart,
        GraphNodeInspection<TNodeKey> inspectedTarget
    )
    {
        // WHY: Required membership is independent of traversal admission and an empty output filter.
        if (!inspectedStart.IsAdmitted
            || (requiresTarget && !inspectedTarget.IsAdmitted))
        {
            result.Reachability = requiresTarget
                ? false
                : null;

            result.Path = kind is RequestKind.Path
                ? new GraphPathResult<TGraphKey, TNodeKey, TEdgeKey>(null)
                : null;

            return true;
        }

        if (!requiresTarget
            || !_source.NodeComparer.Equals(inspectedStart.CanonicalKey, inspectedTarget.CanonicalKey))
        {
            return false;
        }

        result.Reachability = true;

        if (kind is RequestKind.Path)
        {
            result.Path = new GraphPathResult<TGraphKey, TNodeKey, TEdgeKey>(
                new GraphPath<TGraphKey, TNodeKey, TEdgeKey>(
                    new NodeReference<TGraphKey, TNodeKey>(_source.Graph, inspectedStart.CanonicalKey),
                    []));
        }

        return true;
    }

    /// <summary>Applies one search visit to the requested output; returns whether the target was reached.</summary>
    private bool Accept(
        ref TraversalOutput output,
        SearchResult result,
        BreadthFirstSearch<TGraphKey, TNodeKey, TEdgeKey> search,
        GraphExecutionScope execution,
        bool includeAnchor,
        Func<TNodeKey, bool>? nodePredicate,
        Func<TEdgeKey, bool>? edgePredicate,
        TNodeKey start,
        bool requiresTarget,
        GraphNodeInspection<TNodeKey> target
    )
    {
        var visit = search.Current;
        var kind = result.Kind;

        if (requiresTarget && _source.NodeComparer.Equals(visit.NodeKey, target.CanonicalKey))
        {
            result.Reachability = true;

            if (kind is RequestKind.Path)
            {
                var path = GraphPathReconstruction.Create(
                    _source.Graph,
                    search.State,
                    visit.WitnessIndex,
                    execution);

                // WHY: The final witness remains search-owned until cleanup and terminal transfer finish.
                output.Reservations += path.Count;
                result.Path = new GraphPathResult<TGraphKey, TNodeKey, TEdgeKey>(path);
            }

            return true;
        }

        if (kind is RequestKind.ReachableSet
            && (!visit.IsSeed || includeAnchor)
            && (nodePredicate?.Invoke(visit.NodeKey) ?? true))
        {
            execution.Retain(1);
            output.Reservations++;
            result.Nodes!.Add(new NodeReference<TGraphKey, TNodeKey>(_source.Graph, visit.NodeKey));
        }
        else if (kind is RequestKind.Neighbors
            && !visit.IsSeed)
        {
            var self = _source.NodeComparer.Equals(visit.NodeKey, start);
            var firstNeighbor = visit.IsDiscovered || (self && !output.EmittedSelfNeighbor);
            output.EmittedSelfNeighbor |= self;

            if (firstNeighbor && (nodePredicate?.Invoke(visit.NodeKey) ?? true))
            {
                execution.Retain(1);
                output.Reservations++;
                result.Nodes!.Add(new NodeReference<TGraphKey, TNodeKey>(_source.Graph, visit.NodeKey));
            }
        }
        else if (kind is RequestKind.Edges
            && !visit.IsSeed
            && (edgePredicate?.Invoke(visit.Arc.EdgeKey) ?? true)
            && !output.EmittedEdges!.Contains(visit.Arc.EdgeKey))
        {
            execution.Retain(1);
            output.HelperReservations++;
            output.EmittedEdges.Add(visit.Arc.EdgeKey);
            execution.Retain(1);
            output.Reservations++;
            result.Edges!.Add(ProjectEdge(in visit));
        }

        return false;
    }

    /// <summary>Releases the terminal's reservations and applies its partial-stop or failure contract.</summary>
    private static SearchResult Finish(
        SearchResult result,
        TraversalOutput output,
        GraphExecutionScope execution,
        bool searchCleanupFailed,
        bool allowPartial,
        Exception? failure,
        CancellationToken cancellationToken
    )
    {
        output.EmittedEdges?.Clear();
        var beforeHelperRelease = failure;
        failure = GraphReadCleanup.Release(execution, output.HelperReservations, failure);
        var cleanupFailed = searchCleanupFailed || !ReferenceEquals(beforeHelperRelease, failure);

        if (failure is null)
        {
            try
            {
                execution.Checkpoint(cancellationToken);
            }
            catch (Exception primary)
            {
                failure = primary;
            }
        }

        if (failure is GraphBudgetExceededException budget
            && execution.IsEligibleBudgetStop(budget)
            && allowPartial
            && !cleanupFailed)
        {
            result.StopReason = budget.StopReason;
            result.Reachability = null;
            result.Path?.Path?.Discard();
            result.Path = null;
        }
        else if (failure is not null)
        {
            result.Nodes?.Clear();
            result.Edges?.Clear();
            result.Path?.Path?.Discard();
            result.Path = null;
        }

        // WHY: The existing output buffer moves to the caller; a stop never triggers a new projection/copy.
        var beforeOutputRelease = failure;
        failure = GraphReadCleanup.Release(execution, output.Reservations, failure);
        cleanupFailed |= !ReferenceEquals(beforeOutputRelease, failure);

        if (failure is not null
            && !(failure is GraphBudgetExceededException ownedBudget
                && execution.IsEligibleBudgetStop(ownedBudget)
                && allowPartial
                && !cleanupFailed))
        {
            result.Nodes?.Clear();
            result.Edges?.Clear();
            result.Path?.Path?.Discard();
            result.Path = null;
            GraphReadCleanup.Throw(failure);
        }

        return result;
    }

    /// <summary>Projects original endpoint order from the currently borrowed oriented row.</summary>
    private EdgeReference<TGraphKey, TNodeKey, TEdgeKey> ProjectEdge(
        in GraphSearchVisit<TNodeKey, TEdgeKey> visit
    )
    {
        ref readonly var arc = ref visit.Arc;

        return new EdgeReference<TGraphKey, TNodeKey, TEdgeKey>(
            _source.Graph,
            arc.EdgeKey,
            arc.IsReversed
                ? arc.Neighbor
                : visit.CurrentNode,
            arc.IsReversed
                ? visit.CurrentNode
                : arc.Neighbor,
            arc.Kind);
    }

    /// <summary>Counts one traversal terminal's reservations and remembers its emitted edges.</summary>
    private struct TraversalOutput
    {
        internal long Reservations;
        internal long HelperReservations;
        internal bool EmittedSelfNeighbor;
        internal readonly HashSet<TEdgeKey>? EmittedEdges;

        internal TraversalOutput(
            HashSet<TEdgeKey>? emittedEdges
        )
        {
            EmittedEdges = emittedEdges;
        }
    }

    /// <summary>Owns requested output buffers for transfer without projecting visited state after a stop.</summary>
    private sealed class SearchResult
    {
        /// <summary>Creates headers only for outputs requested by the terminal.</summary>
        internal SearchResult(
            RequestKind kind
        )
        {
            Kind = kind;

            if (kind is RequestKind.ReachableSet or RequestKind.Neighbors)
            {
                Nodes = [];
            }
            else if (kind is RequestKind.Edges)
            {
                Edges = [];
            }
        }

        internal RequestKind Kind { get; }

        /// <summary>Gets the requested node output buffer.</summary>
        internal List<NodeReference<TGraphKey, TNodeKey>>? Nodes { get; }

        /// <summary>Gets the requested original-edge output buffer.</summary>
        internal List<EdgeReference<TGraphKey, TNodeKey, TEdgeKey>>? Edges { get; }

        /// <summary>Gets or sets a proved reachability answer.</summary>
        internal bool? Reachability { get; set; }

        /// <summary>Gets or sets a completely reconstructed proved path result.</summary>
        internal GraphPathResult<TGraphKey, TNodeKey, TEdgeKey>? Path { get; set; }

        /// <summary>Gets or sets the completed proof or explicit exploratory stop.</summary>
        internal GraphStopReason StopReason { get; set; }
    }
}
