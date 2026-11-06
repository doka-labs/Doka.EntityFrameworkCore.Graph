namespace Doka.Graph;

/// <summary>Coordinates structural terminals over one operation-bound source and shared execution policy.</summary>
internal sealed class GraphTraversal<TGraphKey, TNodeKey, TEdgeKey>
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    private readonly GraphQueryOptions? _defaults;
    private readonly GraphQueryOptions? _hardLimits;
    private readonly IGraphReadSource<TGraphKey, TNodeKey, TEdgeKey> _source;
    private readonly TimeProvider? _timeProvider;

    /// <summary>Binds an immutable read contract without starting execution or owning the host context.</summary>
    internal GraphTraversal(
        IGraphReadSource<TGraphKey, TNodeKey, TEdgeKey> source,
        GraphQueryOptions? defaults = null,
        GraphQueryOptions? hardLimits = null,
        TimeProvider? timeProvider = null
    )
    {
        ArgumentNullException.ThrowIfNull(source);
        source.Graph.EnsureValid();
        ArgumentNullException.ThrowIfNull(source.Rules);
        ArgumentNullException.ThrowIfNull(source.NodeComparer);
        ArgumentNullException.ThrowIfNull(source.EdgeComparer);
        defaults?.Validate();
        hardLimits?.Validate();

        _source = source;
        _defaults = defaults;
        _hardLimits = hardLimits;
        _timeProvider = timeProvider;
    }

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

    /// <summary>Streams exact reachable references with one execution clock spanning consumer pauses.</summary>
    /// <remarks>First MoveNext starts execution. Dispose releases held output and readers.</remarks>
    internal async IAsyncEnumerable<NodeReference<TGraphKey, TNodeKey>> ReachableStream(
        TNodeKey start,
        GraphTraversalDirection direction,
        bool includeAnchor,
        Func<TNodeKey, bool>? outputPredicate,
        GraphQueryOptions? options,
        [EnumeratorCancellation] CancellationToken cancellationToken
    )
    {
        ValidateRequest(start, default!, false, direction);
        var execution = CreateExecution(options, cancellationToken);
        var inspected = await InspectRequiredAsync(start, execution, cancellationToken)
            .ConfigureAwait(false);

        if (!inspected.IsAdmitted)
        {
            execution.Checkpoint(cancellationToken);

            yield break;
        }

        var search = new BreadthFirstSearch<TGraphKey, TNodeKey, TEdgeKey>(
            _source,
            execution,
            inspected.CanonicalKey,
            direction,
            false,
            false,
            false,
            true,
            cancellationToken);

        Exception? failure = null;

        try
        {
            while (true)
            {
                var hasOutput = false;
                var reserved = false;
                NodeReference<TGraphKey, TNodeKey> value = default;

                try
                {
                    if (!await search
                        .MoveNextAsync()
                        .ConfigureAwait(false))
                    {
                        break;
                    }

                    var visit = search.Current;

                    if ((!visit.IsSeed || includeAnchor)
                        && (outputPredicate?.Invoke(visit.NodeKey) ?? true))
                    {
                        execution.Retain(1);
                        reserved = true;
                        value = new NodeReference<TGraphKey, TNodeKey>(_source.Graph, visit.NodeKey);
                        hasOutput = true;
                    }
                }
                catch (Exception primary)
                {
                    failure = primary;

                    if (reserved)
                    {
                        failure = GraphReadCleanup.Release(execution, 1, failure);
                    }

                    break;
                }

                if (hasOutput)
                {
                    try
                    {
                        yield return value;
                    }
                    finally
                    {
                        failure = GraphReadCleanup.Release(execution, 1, failure);
                    }

                    if (failure is not null)
                    {
                        break;
                    }
                }
            }
        }
        finally
        {
            failure = await GraphReadCleanup
                .CaptureAsync(search, failure)
                .ConfigureAwait(false);

            GraphReadCleanup.Throw(failure);
        }
    }

    /// <summary>Coordinates required operands, requested output ownership and explicit completion modes.</summary>
    private async ValueTask<SearchResult> RunAsync(
        RequestKind kind,
        TNodeKey start,
        TNodeKey target,
        GraphTraversalDirection direction,
        bool includeAnchor,
        Func<TNodeKey, bool>? nodePredicate,
        Func<TEdgeKey, bool>? edgePredicate,
        GraphQueryOptions? options,
        bool allowPartial,
        CancellationToken cancellationToken
    )
    {
        var requiresTarget = kind is RequestKind.Reachability or RequestKind.Path;
        ValidateRequest(start, target, requiresTarget, direction);
        var execution = CreateExecution(options, cancellationToken);
        var result = new SearchResult(kind);
        BreadthFirstSearch<TGraphKey, TNodeKey, TEdgeKey>? search = null;
        var emittedEdges = kind is RequestKind.Edges
            ? new HashSet<TEdgeKey>(_source.EdgeComparer)
            : null;

        long outputReservations = 0;
        long helperReservations = 0;
        Exception? failure = null;

        try
        {
            var inspectedStart = await InspectRequiredAsync(start, execution, cancellationToken)
                .ConfigureAwait(false);

            var inspectedTarget = requiresTarget
                ? await InspectRequiredAsync(target, execution, cancellationToken)
                    .ConfigureAwait(false)
                : default;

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
            }
            else if (requiresTarget
                && _source.NodeComparer.Equals(inspectedStart.CanonicalKey, inspectedTarget.CanonicalKey))
            {
                result.Reachability = true;

                if (kind is RequestKind.Path)
                {
                    result.Path = new GraphPathResult<TGraphKey, TNodeKey, TEdgeKey>(
                        new GraphPath<TGraphKey, TNodeKey, TEdgeKey>(
                            new NodeReference<TGraphKey, TNodeKey>(_source.Graph, inspectedStart.CanonicalKey),
                            Array.Empty<GraphStep<TGraphKey, TNodeKey, TEdgeKey>>()));
                }
            }
            else if (requiresTarget
                && !allowPartial
                && (options?.Algorithms ?? _defaults?.Algorithms)?.BidirectionalPairs is true)
            {
                var proof = await new GraphBidirectionalSearch<TGraphKey, TNodeKey, TEdgeKey>(
                        _source,
                        execution,
                        kind is RequestKind.Path)
                    .RunAsync(
                        inspectedStart.CanonicalKey,
                        inspectedTarget.CanonicalKey,
                        direction,
                        cancellationToken)
                    .ConfigureAwait(false);

                result.Reachability = proof.Found;

                if (kind is RequestKind.Path)
                {
                    result.Path = new GraphPathResult<TGraphKey, TNodeKey, TEdgeKey>(proof.Path);
                    outputReservations += proof.Path?.Count ?? 0;
                }
            }
            else
            {
                var directOnly = kind is RequestKind.Neighbors or RequestKind.Edges;
                search = new BreadthFirstSearch<TGraphKey, TNodeKey, TEdgeKey>(
                    _source,
                    execution,
                    inspectedStart.CanonicalKey,
                    direction,
                    kind is RequestKind.Path,
                    directOnly,
                    directOnly,
                    kind is not RequestKind.Edges,
                    cancellationToken);

                var emittedSelfNeighbor = false;

                while (await search
                    .MoveNextAsync()
                    .ConfigureAwait(false))
                {
                    var visit = search.Current;

                    if (requiresTarget && _source.NodeComparer.Equals(visit.NodeKey, inspectedTarget.CanonicalKey))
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
                            outputReservations += path.Count;
                            result.Path = new GraphPathResult<TGraphKey, TNodeKey, TEdgeKey>(path);
                        }

                        break;
                    }

                    if (kind is RequestKind.ReachableSet
                        && (!visit.IsSeed || includeAnchor)
                        && (nodePredicate?.Invoke(visit.NodeKey) ?? true))
                    {
                        execution.Retain(1);
                        outputReservations++;
                        result.Nodes!.Add(new NodeReference<TGraphKey, TNodeKey>(_source.Graph, visit.NodeKey));
                    }
                    else if (kind is RequestKind.Neighbors
                        && !visit.IsSeed)
                    {
                        var self = _source.NodeComparer.Equals(visit.NodeKey, inspectedStart.CanonicalKey);
                        var firstNeighbor = visit.IsDiscovered || (self && !emittedSelfNeighbor);
                        emittedSelfNeighbor |= self;

                        if (firstNeighbor && (nodePredicate?.Invoke(visit.NodeKey) ?? true))
                        {
                            execution.Retain(1);
                            outputReservations++;
                            result.Nodes!.Add(new NodeReference<TGraphKey, TNodeKey>(_source.Graph, visit.NodeKey));
                        }
                    }
                    else if (kind is RequestKind.Edges
                        && !visit.IsSeed
                        && (edgePredicate?.Invoke(visit.Arc.EdgeKey) ?? true)
                        && !emittedEdges!.Contains(visit.Arc.EdgeKey))
                    {
                        execution.Retain(1);
                        helperReservations++;
                        emittedEdges.Add(visit.Arc.EdgeKey);
                        execution.Retain(1);
                        outputReservations++;
                        result.Edges!.Add(ProjectEdge(in visit));
                    }
                }

                if (requiresTarget && result.Reachability is null)
                {
                    result.Reachability = false;

                    if (kind is RequestKind.Path)
                    {
                        result.Path = new GraphPathResult<TGraphKey, TNodeKey, TEdgeKey>(null);
                    }
                }
            }

            execution.Checkpoint(cancellationToken);
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = await GraphReadCleanup
            .CaptureAsync(search, failure)
            .ConfigureAwait(false);

        emittedEdges?.Clear();
        var beforeHelperRelease = failure;
        failure = GraphReadCleanup.Release(execution, helperReservations, failure);
        var cleanupFailed = (search?.CleanupFailed ?? false) || !ReferenceEquals(beforeHelperRelease, failure);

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
        failure = GraphReadCleanup.Release(execution, outputReservations, failure);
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

    /// <summary>Starts one clock only when a terminal actually executes.</summary>
    private GraphExecutionScope CreateExecution(
        GraphQueryOptions? options,
        CancellationToken cancellationToken
    )
    {
        var limits = GraphQueryOptions.Resolve(options, _defaults, _hardLimits);

        return new GraphExecutionScope(
            limits,
            _timeProvider,
            limits.Algorithms?.StructuralObservations,
            cancellationToken);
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

    /// <summary>Names only terminal modes actively consumed by this coordinator.</summary>
    private enum RequestKind
    {
        Reachability,
        ReachableSet,
        Neighbors,
        Edges,
        Path,
    }

    /// <summary>Owns requested output buffers for transfer without projecting visited state after a stop.</summary>
    private sealed class SearchResult
    {
        /// <summary>Creates headers only for outputs requested by the terminal.</summary>
        internal SearchResult(
            RequestKind kind
        )
        {
            if (kind is RequestKind.ReachableSet or RequestKind.Neighbors)
            {
                Nodes = new List<NodeReference<TGraphKey, TNodeKey>>();
            }
            else if (kind is RequestKind.Edges)
            {
                Edges = new List<EdgeReference<TGraphKey, TNodeKey, TEdgeKey>>();
            }
        }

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
