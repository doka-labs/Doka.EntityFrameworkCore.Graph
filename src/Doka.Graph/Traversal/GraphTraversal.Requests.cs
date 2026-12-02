namespace Doka.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal sealed partial class GraphTraversal<TGraphKey, TNodeKey, TEdgeKey>
{
    /// <summary>Proves structural reachability, including an existing admitted node's reflexive route.</summary>
    internal async ValueTask<bool> CanReachAsync(
        TNodeKey start,
        TNodeKey target,
        GraphTraversalDirection direction,
        GraphQueryOptions? options,
        CancellationToken cancellationToken
    )
    {
        var result = await RunAsync(
                RequestKind.Reachability,
                start,
                target,
                direction,
                false,
                null,
                null,
                options,
                false,
                cancellationToken)
            .ConfigureAwait(false);

        return result.Reachability!.Value;
    }

    /// <summary>Returns a complete reachable set; an output-only predicate never prunes intermediates.</summary>
    internal async ValueTask<IReadOnlyList<NodeReference<TGraphKey, TNodeKey>>> ReachableAsync(
        TNodeKey start,
        GraphTraversalDirection direction,
        bool includeAnchor,
        Func<TNodeKey, bool>? outputPredicate,
        GraphQueryOptions? options,
        CancellationToken cancellationToken
    )
    {
        var result = await RunAsync(
                RequestKind.ReachableSet,
                start,
                default!,
                direction,
                includeAnchor,
                outputPredicate,
                null,
                options,
                false,
                cancellationToken)
            .ConfigureAwait(false);

        return new GraphSetExploration<NodeReference<TGraphKey, TNodeKey>>(result.Nodes!, result.StopReason);
    }

    /// <summary>Explicitly permits an undecided reachability answer when an optional budget stops proof.</summary>
    internal async ValueTask<GraphReachabilityExploration> ExploreReachabilityAsync(
        TNodeKey start,
        TNodeKey target,
        GraphTraversalDirection direction,
        GraphQueryOptions? options,
        CancellationToken cancellationToken
    )
    {
        var result = await RunAsync(
                RequestKind.Reachability,
                start,
                target,
                direction,
                false,
                null,
                null,
                options,
                true,
                cancellationToken)
            .ConfigureAwait(false);

        return new GraphReachabilityExploration(result.Reachability, result.StopReason);
    }

    /// <summary>Transfers only outputs already retained during the explicitly exploratory search.</summary>
    internal async ValueTask<GraphSetExploration<NodeReference<TGraphKey, TNodeKey>>> ExploreReachableAsync(
        TNodeKey start,
        GraphTraversalDirection direction,
        bool includeAnchor,
        Func<TNodeKey, bool>? outputPredicate,
        GraphQueryOptions? options,
        CancellationToken cancellationToken
    )
    {
        var result = await RunAsync(
                RequestKind.ReachableSet,
                start,
                default!,
                direction,
                includeAnchor,
                outputPredicate,
                null,
                options,
                true,
                cancellationToken)
            .ConfigureAwait(false);

        return new GraphSetExploration<NodeReference<TGraphKey, TNodeKey>>(result.Nodes!, result.StopReason);
    }

    /// <summary>Returns distinct directly admitted neighbors, including a stored admitted self-loop.</summary>
    internal async ValueTask<IReadOnlyList<NodeReference<TGraphKey, TNodeKey>>> NeighborsAsync(
        TNodeKey start,
        GraphTraversalDirection direction,
        Func<TNodeKey, bool>? outputPredicate,
        GraphQueryOptions? options,
        CancellationToken cancellationToken
    )
    {
        var result = await RunAsync(
                RequestKind.Neighbors,
                start,
                default!,
                direction,
                false,
                outputPredicate,
                null,
                options,
                false,
                cancellationToken)
            .ConfigureAwait(false);

        return new GraphSetExploration<NodeReference<TGraphKey, TNodeKey>>(result.Nodes!, result.StopReason);
    }

    /// <summary>Returns distinct directly usable original edges, preserving parallel identities.</summary>
    internal async ValueTask<IReadOnlyList<EdgeReference<TGraphKey, TNodeKey, TEdgeKey>>> EdgesAsync(
        TNodeKey start,
        GraphTraversalDirection direction,
        Func<TEdgeKey, bool>? outputPredicate,
        GraphQueryOptions? options,
        CancellationToken cancellationToken
    )
    {
        var result = await RunAsync(
                RequestKind.Edges,
                start,
                default!,
                direction,
                false,
                null,
                outputPredicate,
                options,
                false,
                cancellationToken)
            .ConfigureAwait(false);

        return new GraphSetExploration<EdgeReference<TGraphKey, TNodeKey, TEdgeKey>>(
            result.Edges!,
            result.StopReason);
    }

    /// <summary>Finds an admissible path using the shared breadth-first reference traversal.</summary>
    internal ValueTask<GraphPathResult<TGraphKey, TNodeKey, TEdgeKey>> FindPathAsync(
        TNodeKey start,
        TNodeKey target,
        GraphTraversalDirection direction,
        GraphQueryOptions? options,
        CancellationToken cancellationToken
    ) => ShortestPathAsync(start, target, direction, options, cancellationToken);

    /// <summary>Proves a minimum-edge path without imposing a winner among remaining ties.</summary>
    internal async ValueTask<GraphPathResult<TGraphKey, TNodeKey, TEdgeKey>> ShortestPathAsync(
        TNodeKey start,
        TNodeKey target,
        GraphTraversalDirection direction,
        GraphQueryOptions? options,
        CancellationToken cancellationToken
    )
    {
        var result = await RunAsync(
                RequestKind.Path,
                start,
                target,
                direction,
                false,
                null,
                null,
                options,
                false,
                cancellationToken)
            .ConfigureAwait(false);

        return result.Path!;
    }

    /// <summary>Explicitly permits an undecided path result without reporting an incomplete stop as NoRoute.</summary>
    internal ValueTask<GraphPathExploration<TGraphKey, TNodeKey, TEdgeKey>> ExploreFindPathAsync(
        TNodeKey start,
        TNodeKey target,
        GraphTraversalDirection direction,
        GraphQueryOptions? options,
        CancellationToken cancellationToken
    ) => ExploreShortestPathAsync(start, target, direction, options, cancellationToken);

    /// <summary>Returns a path only after its whole stable witness fits the same execution budget.</summary>
    internal async ValueTask<GraphPathExploration<TGraphKey, TNodeKey, TEdgeKey>> ExploreShortestPathAsync(
        TNodeKey start,
        TNodeKey target,
        GraphTraversalDirection direction,
        GraphQueryOptions? options,
        CancellationToken cancellationToken
    )
    {
        var result = await RunAsync(
                RequestKind.Path,
                start,
                target,
                direction,
                false,
                null,
                null,
                options,
                true,
                cancellationToken)
            .ConfigureAwait(false);

        return new GraphPathExploration<TGraphKey, TNodeKey, TEdgeKey>(result.Path, result.StopReason);
    }

    /// <summary>Qualifies required identity and admission without inspecting every discovered neighbor.</summary>
    private async ValueTask<GraphNodeInspection<TNodeKey>> InspectRequiredAsync(
        TNodeKey key,
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    )
    {
        execution.Checkpoint(cancellationToken);
        var inspected = await _source
            .InspectNodeAsync(key, execution, cancellationToken)
            .ConfigureAwait(false);

        execution.Checkpoint(cancellationToken);

        if (!inspected.Exists)
        {
            throw new GraphReferenceException(
                GraphReferenceRole.Node,
                "A required node is absent from the qualified graph population.");
        }

        return inspected;
    }

    /// <summary>Rejects malformed CLR requests before the execution clock or host reads begin.</summary>
    private static void ValidateRequest(
        TNodeKey start,
        TNodeKey target,
        bool requiresTarget,
        GraphTraversalDirection direction
    )
    {
        ArgumentNullException.ThrowIfNull(start);

        if (requiresTarget)
        {
            ArgumentNullException.ThrowIfNull(target);
        }

        if (direction is not (GraphTraversalDirection.Forward or GraphTraversalDirection.Reverse))
        {
            throw new ArgumentOutOfRangeException(nameof(direction));
        }
    }
}
