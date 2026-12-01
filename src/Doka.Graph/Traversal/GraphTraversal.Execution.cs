namespace Doka.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal sealed partial class GraphTraversal<TGraphKey, TNodeKey, TEdgeKey>
{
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

        var search = StreamSearch(execution, inspected.CanonicalKey, direction, cancellationToken);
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

    /// <summary>
    /// Starts the breadth-first search that streams reachable nodes without retaining their witnesses.
    /// </summary>
    private BreadthFirstSearch<TGraphKey, TNodeKey, TEdgeKey> StreamSearch(
        GraphExecutionScope execution,
        TNodeKey start,
        GraphTraversalDirection direction,
        CancellationToken cancellationToken
    ) => new(
        _source,
        execution,
        start,
        direction,
        false,
        false,
        false,
        true,
        cancellationToken);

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
        var output = new TraversalOutput(EdgeSet(kind));

        Exception? failure = null;

        try
        {
            var inspectedStart = await InspectRequiredAsync(start, execution, cancellationToken)
                .ConfigureAwait(false);

            var inspectedTarget = requiresTarget
                ? await InspectRequiredAsync(target, execution, cancellationToken)
                    .ConfigureAwait(false)
                : default;

            var resolved = TryResolveTrivially(result, kind, requiresTarget, inspectedStart, inspectedTarget);

            if (!resolved
                && UsesPairProof(options, requiresTarget, allowPartial))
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

                output.Reservations += AcceptProof(result, proof);
            }
            else if (!resolved)
            {
                search = CreateSearch(kind, execution, inspectedStart.CanonicalKey, direction, cancellationToken);

                while (await search
                    .MoveNextAsync()
                    .ConfigureAwait(false))
                {
                    if (Accept(
                        ref output,
                        result,
                        search,
                        execution,
                        includeAnchor,
                        nodePredicate,
                        edgePredicate,
                        inspectedStart.CanonicalKey,
                        requiresTarget,
                        inspectedTarget))
                    {
                        break;
                    }
                }

                if (requiresTarget)
                {
                    CompleteUnreached(result);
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

        return Finish(
            result,
            output,
            execution,
            search?.CleanupFailed ?? false,
            allowPartial,
            failure,
            cancellationToken);
    }

    private HashSet<TEdgeKey>? EdgeSet(
        RequestKind kind
    ) => kind is RequestKind.Edges
        ? new HashSet<TEdgeKey>(_source.EdgeComparer)
        : null;

    private bool UsesPairProof(
        GraphQueryOptions? options,
        bool requiresTarget,
        bool allowPartial
    ) => requiresTarget
        && !allowPartial
        && (options?.Algorithms ?? _defaults?.Algorithms)?.BidirectionalPairs is true;

    /// <summary>Starts the breadth-first search that serves one terminal kind.</summary>
    private BreadthFirstSearch<TGraphKey, TNodeKey, TEdgeKey> CreateSearch(
        RequestKind kind,
        GraphExecutionScope execution,
        TNodeKey start,
        GraphTraversalDirection direction,
        CancellationToken cancellationToken
    )
    {
        var directOnly = kind is RequestKind.Neighbors or RequestKind.Edges;

        return new BreadthFirstSearch<TGraphKey, TNodeKey, TEdgeKey>(
            _source,
            execution,
            start,
            direction,
            kind is RequestKind.Path,
            directOnly,
            directOnly,
            kind is not RequestKind.Edges,
            cancellationToken);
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
}
