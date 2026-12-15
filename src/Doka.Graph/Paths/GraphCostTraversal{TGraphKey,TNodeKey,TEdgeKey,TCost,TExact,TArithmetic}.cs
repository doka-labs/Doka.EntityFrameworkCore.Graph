namespace Doka.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
/// <summary>Coordinates qualified static-cost terminals and owned outputs under one execution scope.</summary>
internal sealed partial class GraphCostTraversal<TGraphKey, TNodeKey, TEdgeKey, TCost, TExact, TArithmetic>
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
    where TCost : struct
    where TExact : struct
    where TArithmetic : struct, IGraphCostArithmetic<TCost, TExact>
{
    private readonly GraphQueryOptions? _defaults;
    private readonly GraphCostDiagnostics? _diagnostics;
    private readonly GraphQueryOptions? _hardLimits;
    private readonly IGraphCostReadSource<TGraphKey, TNodeKey, TEdgeKey, TCost> _source;
    private readonly GraphCostSearchStrategy _strategy;
    private readonly TimeProvider? _timeProvider;

    /// <summary>Binds immutable source/policy metadata without starting execution or owning a host context.</summary>
    internal GraphCostTraversal(
        IGraphCostReadSource<TGraphKey, TNodeKey, TEdgeKey, TCost> source,
        GraphQueryOptions? defaults = null,
        GraphQueryOptions? hardLimits = null,
        TimeProvider? timeProvider = null,
        GraphCostSearchStrategy strategy = GraphCostSearchStrategy.Reference,
        GraphCostDiagnostics? diagnostics = null
    )
    {
        ArgumentNullException.ThrowIfNull(source);
        source.Graph.EnsureValid();
        ArgumentNullException.ThrowIfNull(source.Rules);
        ArgumentNullException.ThrowIfNull(source.NodeComparer);
        ArgumentNullException.ThrowIfNull(source.EdgeComparer);
        defaults?.Validate();
        hardLimits?.Validate();

        if ((strategy
                & ~(GraphCostSearchStrategy.IntegratedRelevance
                    | GraphCostSearchStrategy.Worklist
                    | GraphCostSearchStrategy.CompactArithmetic
                    | GraphCostSearchStrategy.IndexedFrontier
                    | GraphCostSearchStrategy.Bidirectional))
            != 0)
        {
            throw new ArgumentOutOfRangeException(nameof(strategy));
        }

        _source = source;
        _defaults = defaults;
        _hardLimits = hardLimits;
        _timeProvider = timeProvider;
        _strategy = strategy;
        _diagnostics = diagnostics;
        diagnostics?.BindRepresentation(
            Unsafe.SizeOf<TExact>(),
            GraphWeightedState<TNodeKey, TEdgeKey, TCost, TExact, TArithmetic>.LabelPayloadBytes,
            GraphWeightedState<TNodeKey, TEdgeKey, TCost, TExact, TArithmetic>.PriorityBytes);
    }

    /// <summary>Proves an exact nonnegative cost optimum and the minimum hop count beneath that optimum.</summary>
    internal async ValueTask<GraphCostPathResult<TGraphKey, TNodeKey, TEdgeKey, TCost>> MinimumCostAsync(
        TNodeKey start,
        TNodeKey target,
        GraphTraversalDirection direction,
        GraphQueryOptions? options,
        CancellationToken cancellationToken
    )
    {
        var result = await RunAsync(
                start,
                target,
                direction,
                false,
                false,
                options,
                cancellationToken)
            .ConfigureAwait(false);

        return new GraphCostPathResult<TGraphKey, TNodeKey, TEdgeKey, TCost>(result.Path);
    }

    /// <summary>Proves a signed optimum, no route, or a source-reachable target-relevant negative cycle.</summary>
    internal async ValueTask<GraphSignedCostResult<TGraphKey, TNodeKey, TEdgeKey, TCost>> MinimumSignedCostAsync(
        TNodeKey start,
        TNodeKey target,
        GraphTraversalDirection direction,
        GraphQueryOptions? options,
        CancellationToken cancellationToken
    )
    {
        var result = await RunAsync(
                start,
                target,
                direction,
                true,
                false,
                options,
                cancellationToken)
            .ConfigureAwait(false);

        return new GraphSignedCostResult<TGraphKey, TNodeKey, TEdgeKey, TCost>(result.Outcome, result.Path);
    }

    /// <summary>Explicitly permits an admissible nonnegative candidate without an unproved optimum claim.</summary>
    internal async ValueTask<GraphCostPathExploration<
            GraphCostPath<TGraphKey, TNodeKey, TEdgeKey, TCost>,
            GraphCostPathResult<TGraphKey, TNodeKey, TEdgeKey, TCost>>>
        ExploreMinimumCostAsync(
            TNodeKey start,
            TNodeKey target,
            GraphTraversalDirection direction,
            GraphQueryOptions? options,
            CancellationToken cancellationToken
        )
    {
        var result = await RunAsync(
                start,
                target,
                direction,
                false,
                true,
                options,
                cancellationToken)
            .ConfigureAwait(false);

        var proof = result.Proven
            ? new GraphCostPathResult<TGraphKey, TNodeKey, TEdgeKey, TCost>(result.Path)
            : null;

        return new GraphCostPathExploration<GraphCostPath<TGraphKey, TNodeKey, TEdgeKey, TCost>,
            GraphCostPathResult<TGraphKey, TNodeKey, TEdgeKey, TCost>>(result.Path, proof, result.StopReason);
    }

    /// <summary>Explicitly separates signed candidate routes from completed finite or negative-cycle proofs.</summary>
    internal async ValueTask<GraphCostPathExploration<
        GraphCostPath<TGraphKey, TNodeKey, TEdgeKey, TCost>,
        GraphSignedCostResult<TGraphKey, TNodeKey, TEdgeKey, TCost>>> ExploreMinimumSignedCostAsync(
        TNodeKey start,
        TNodeKey target,
        GraphTraversalDirection direction,
        GraphQueryOptions? options,
        CancellationToken cancellationToken
    )
    {
        var result = await RunAsync(
                start,
                target,
                direction,
                true,
                true,
                options,
                cancellationToken)
            .ConfigureAwait(false);

        var proof = result.Proven
            ? new GraphSignedCostResult<TGraphKey, TNodeKey, TEdgeKey, TCost>(result.Outcome, result.Path)
            : null;

        return new GraphCostPathExploration<GraphCostPath<TGraphKey, TNodeKey, TEdgeKey, TCost>,
            GraphSignedCostResult<TGraphKey, TNodeKey, TEdgeKey, TCost>>(result.Path, proof, result.StopReason);
    }

    /// <summary>Checks both required population references before ordinary admission-based negative answers.</summary>
    private async ValueTask<GraphNodeInspection<TNodeKey>> InspectAsync(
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

        return inspected.Exists
            ? inspected
            : throw new GraphReferenceException(
                GraphReferenceRole.Node,
                "A required node is absent from the qualified graph population.");
    }
}
