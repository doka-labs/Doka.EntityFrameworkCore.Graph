namespace Doka.Graph;

/// <summary>Creates the two concrete native arithmetic bindings without exposing an open numeric plugin.</summary>
internal static class GraphCostTraversal
{
    /// <summary>Binds native long weights to the exact integer reference.</summary>
    internal static GraphCostTraversal<TGraphKey, TNodeKey, TEdgeKey, long, ExactInteger, GraphLongCostArithmetic>
        ForLong<TGraphKey, TNodeKey, TEdgeKey>(
            IGraphCostReadSource<TGraphKey, TNodeKey, TEdgeKey, long> source,
            GraphQueryOptions? defaults = null,
            GraphQueryOptions? hardLimits = null,
            TimeProvider? timeProvider = null,
            GraphCostSearchStrategy strategy = GraphCostSearchStrategy.Reference,
            GraphCostDiagnostics? diagnostics = null
        )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull => new(source, defaults, hardLimits, timeProvider, strategy, diagnostics);

    /// <summary>Binds native decimal weights to the exact coefficient/scale reference.</summary>
    internal static GraphCostTraversal<TGraphKey, TNodeKey, TEdgeKey, decimal, ExactDecimal, GraphDecimalCostArithmetic>
        ForDecimal<TGraphKey, TNodeKey, TEdgeKey>(
            IGraphCostReadSource<TGraphKey, TNodeKey, TEdgeKey, decimal> source,
            GraphQueryOptions? defaults = null,
            GraphQueryOptions? hardLimits = null,
            TimeProvider? timeProvider = null,
            GraphCostSearchStrategy strategy = GraphCostSearchStrategy.Reference,
            GraphCostDiagnostics? diagnostics = null
        )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull => new(source, defaults, hardLimits, timeProvider, strategy, diagnostics);

    /// <summary>Binds actual integer labels to losslessly widening compact arithmetic.</summary>
    internal static GraphCostTraversal<TGraphKey, TNodeKey, TEdgeKey, long, CompactInteger,
        GraphCompactLongCostArithmetic> ForCompactLong<TGraphKey, TNodeKey, TEdgeKey>(
        IGraphCostReadSource<TGraphKey, TNodeKey, TEdgeKey, long> source,
        GraphQueryOptions? defaults = null,
        GraphQueryOptions? hardLimits = null,
        TimeProvider? timeProvider = null,
        GraphCostSearchStrategy strategy = GraphCostSearchStrategy.CompactArithmetic,
        GraphCostDiagnostics? diagnostics = null
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull => new(source, defaults, hardLimits, timeProvider, strategy, diagnostics);

    /// <summary>Binds actual decimal labels to losslessly widening coefficient arithmetic.</summary>
    internal static GraphCostTraversal<TGraphKey, TNodeKey, TEdgeKey, decimal, CompactDecimal,
        GraphCompactDecimalCostArithmetic> ForCompactDecimal<TGraphKey, TNodeKey, TEdgeKey>(
        IGraphCostReadSource<TGraphKey, TNodeKey, TEdgeKey, decimal> source,
        GraphQueryOptions? defaults = null,
        GraphQueryOptions? hardLimits = null,
        TimeProvider? timeProvider = null,
        GraphCostSearchStrategy strategy = GraphCostSearchStrategy.CompactArithmetic,
        GraphCostDiagnostics? diagnostics = null
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull => new(source, defaults, hardLimits, timeProvider, strategy, diagnostics);
}

/// <summary>Coordinates qualified static-cost terminals and owned outputs under one execution scope.</summary>
internal sealed class GraphCostTraversal<TGraphKey, TNodeKey, TEdgeKey, TCost, TExact, TArithmetic>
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
        GraphCostPathResult<TGraphKey, TNodeKey, TEdgeKey, TCost>>> ExploreMinimumCostAsync(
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

    /// <summary>
    /// Keeps source qualification, relevance, solver and output preparation in one budget and failure boundary.
    /// </summary>
    private async ValueTask<RunResult> RunAsync(
        TNodeKey start,
        TNodeKey target,
        GraphTraversalDirection direction,
        bool signed,
        bool exploratory,
        GraphQueryOptions? options,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(start);
        ArgumentNullException.ThrowIfNull(target);

        if (direction is not (GraphTraversalDirection.Forward or GraphTraversalDirection.Reverse))
        {
            throw new ArgumentOutOfRangeException(nameof(direction));
        }

        var execution = new GraphExecutionScope(
            GraphQueryOptions.Resolve(options, _defaults, _hardLimits),
            _timeProvider,
            _diagnostics?.Observations,
            cancellationToken);

        GraphWeightedState<TNodeKey, TEdgeKey, TCost, TExact, TArithmetic>? state = null;
        GraphTargetRelevance<TGraphKey, TNodeKey, TEdgeKey>? relevance = null;
        GraphIntegratedCostRelevance<TGraphKey, TNodeKey, TEdgeKey>? integratedRelevance = null;
        GraphCostQualification? qualification = null;
        OutputOwner? output = null;
        var result = new RunResult();
        Exception? failure = null;

        try
        {
            var inspectedStart = await InspectAsync(start, execution, cancellationToken)
                .ConfigureAwait(false);

            var inspectedTarget = await InspectAsync(target, execution, cancellationToken)
                .ConfigureAwait(false);

            if (inspectedStart.IsAdmitted
                && inspectedTarget.IsAdmitted)
            {
                var canonicalStart = inspectedStart.CanonicalKey;
                var canonicalTarget = inspectedTarget.CanonicalKey;

                if (!signed)
                {
                    qualification = new GraphCostQualification();
                    await _source
                        .EnsureCostContractAsync(
                            canonicalStart,
                            canonicalTarget,
                            direction,
                            qualification,
                            execution,
                            cancellationToken)
                        .ConfigureAwait(false);

                    execution.Checkpoint(cancellationToken);
                }
                else if ((_strategy & GraphCostSearchStrategy.IntegratedRelevance) != 0)
                {
                    integratedRelevance = new GraphIntegratedCostRelevance<TGraphKey, TNodeKey, TEdgeKey>(
                        _source,
                        canonicalTarget,
                        direction,
                        execution);
                }
                else
                {
                    relevance = new GraphTargetRelevance<TGraphKey, TNodeKey, TEdgeKey>(
                        execution,
                        _source.NodeComparer);

                    await relevance
                        .BuildAsync(_source, canonicalTarget, direction, cancellationToken)
                        .ConfigureAwait(false);
                }

                state = new GraphWeightedState<TNodeKey, TEdgeKey, TCost, TExact, TArithmetic>(
                    execution,
                    _source.NodeComparer,
                    (_strategy & GraphCostSearchStrategy.IndexedFrontier) != 0);

                output = new OutputOwner(_source.Graph, state, execution);
                Action<int>? candidateChanged = exploratory
                    ? output.PrepareCandidate
                    : null;

                var winner = signed
                    && (_strategy
                        & (GraphCostSearchStrategy.Worklist
                            | GraphCostSearchStrategy.IntegratedRelevance))
                    != 0
                        ? await GraphWorklistCostSearch
                            .RunAsync(
                                _source,
                                canonicalStart,
                                canonicalTarget,
                                direction,
                                (IGraphCostRelevance<TNodeKey>?)integratedRelevance ?? relevance!,
                                execution,
                                state,
                                candidateChanged,
                                cancellationToken)
                            .ConfigureAwait(false)
                        : signed
                            ? await BellmanFordSearch
                                .RunAsync(
                                    _source,
                                    canonicalStart,
                                    canonicalTarget,
                                    direction,
                                    relevance!,
                                    execution,
                                    state,
                                    candidateChanged,
                                    cancellationToken)
                                .ConfigureAwait(false)
                            : (_strategy & GraphCostSearchStrategy.Bidirectional) != 0
                                ? await GraphBidirectionalCostSearch
                                    .RunAsync(
                                        _source,
                                        canonicalStart,
                                        canonicalTarget,
                                        direction,
                                        execution,
                                        state,
                                        candidateChanged,
                                        (_strategy & GraphCostSearchStrategy.IndexedFrontier) != 0,
                                        cancellationToken)
                                    .ConfigureAwait(false)
                                : await DijkstraSearch
                                    .RunAsync(
                                        _source,
                                        canonicalStart,
                                        canonicalTarget,
                                        direction,
                                        execution,
                                        state,
                                        candidateChanged,
                                        cancellationToken)
                                    .ConfigureAwait(false);

                if (winner >= 0)
                {
                    output.PrepareWinner(winner);
                    result.Outcome = GraphSignedCostOutcome.Found;
                }
                else
                {
                    GraphReadCleanup.Throw(output.Close(false, null));
                    result.Outcome = winner == -2
                        ? GraphSignedCostOutcome.NoFiniteMinimum
                        : GraphSignedCostOutcome.NoRoute;
                }
            }

            execution.Checkpoint(cancellationToken);
            result.Proven = true;
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = GraphReadCleanup.Capture(state, failure);
        var cleanupFailed = (state?.CleanupFailed ?? false) || (qualification?.CleanupFailed ?? false);
        failure = GraphReadCleanup.Capture(relevance, failure);
        cleanupFailed |= relevance?.CleanupFailed ?? false;
        failure = GraphReadCleanup.Capture(integratedRelevance, failure);
        cleanupFailed |= integratedRelevance?.CleanupFailed ?? false;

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

        var partial = exploratory
            && !cleanupFailed
            && failure is GraphBudgetExceededException budget
            && execution.IsEligibleBudgetStop(budget);

        if (partial)
        {
            result.Proven = false;
            result.StopReason = ((GraphBudgetExceededException)failure!).StopReason;
        }

        if (output is not null)
        {
            failure = output.Close(failure is null || partial, failure);
            cleanupFailed |= output.CleanupFailed;
            result.Path = output.Candidate;
        }

        if (failure is not null
            && !(exploratory
                && !cleanupFailed
                && failure is GraphBudgetExceededException ownedBudget
                && execution.IsEligibleBudgetStop(ownedBudget)))
        {
            result.Path = null;
            GraphReadCleanup.Throw(failure);
        }

        return result;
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

        if (!inspected.Exists)
        {
            throw new GraphReferenceException(
                GraphReferenceRole.Node,
                "A required node is absent from the qualified graph population.");
        }

        return inspected;
    }

    /// <summary>Stores fixed proof metadata rather than another growing search relation.</summary>
    private sealed class RunResult
    {
        internal GraphSignedCostOutcome Outcome = GraphSignedCostOutcome.NoRoute;
        internal GraphCostPath<TGraphKey, TNodeKey, TEdgeKey, TCost>? Path;
        internal bool Proven;
        internal GraphStopReason StopReason = GraphStopReason.Completed;
    }

    /// <summary>
    /// Owns at most one already-materialized admissible result, including during an exploratory stop.
    /// </summary>
    private sealed class OutputOwner
    {
        private readonly GraphExecutionScope _execution;
        private readonly GraphReference<TGraphKey> _graph;
        private readonly GraphWeightedState<TNodeKey, TEdgeKey, TCost, TExact, TArithmetic> _state;
        private long _reservations;

        /// <summary>Binds fixed output ownership to the actual operation and its immutable witness versions.</summary>
        internal OutputOwner(
            GraphReference<TGraphKey> graph,
            GraphWeightedState<TNodeKey, TEdgeKey, TCost, TExact, TArithmetic> state,
            GraphExecutionScope execution
        )
        {
            _graph = graph;
            _state = state;
            _execution = execution;
        }

        /// <summary>Gets the already owned route; no budget-stop handler creates one later.</summary>
        internal GraphCostPath<TGraphKey, TNodeKey, TEdgeKey, TCost>? Candidate { get; private set; }

        /// <summary>Gets whether output retirement failed independently of its exception type.</summary>
        internal bool CleanupFailed { get; private set; }

        /// <summary>Prepares a provisional route only if its cost is currently publicly representable.</summary>
        internal void PrepareCandidate(
            int index
        ) => Prepare(index, true);

        /// <summary>Projects the proved winner exactly; a range failure cannot select a worse route instead.</summary>
        internal void PrepareWinner(
            int index
        ) => Prepare(index, false);

        /// <summary>
        /// Transfers or clears the already owned buffer and releases accounting without deadline checks.
        /// </summary>
        internal Exception? Close(
            bool transfer,
            Exception? primary
        )
        {
            if (!transfer)
            {
                Candidate?.Path.Discard();
                Candidate = null;
            }

            var count = _reservations;
            _reservations = 0;
            var failure = GraphReadCleanup.Release(_execution, count, primary);
            CleanupFailed |= !ReferenceEquals(failure, primary);

            if (CleanupFailed)
            {
                Candidate?.Path.Discard();
                Candidate = null;
            }

            return failure;
        }

        /// <summary>
        /// Builds a replacement while the previous candidate is still counted, then retires its actual payload.
        /// </summary>
        private void Prepare(
            int index,
            bool provisional
        )
        {
            TCost cost;

            if (provisional)
            {
                if (!TArithmetic.TryProject(_state.Cost(index), out cost))
                {
                    return;
                }
            }
            else
            {
                cost = TArithmetic.Project(_state.Cost(index));
            }

            if (!provisional
                && Candidate is { } existing
                && existing.Count == _state.Hops(index)
                && TArithmetic.Compare(TArithmetic.Import(existing.Cost), _state.Cost(index)) == 0)
            {
                return;
            }

            var path = GraphPathReconstruction.Create(_graph, _state, index, _execution);
            GraphCostPath<TGraphKey, TNodeKey, TEdgeKey, TCost> replacement;

            try
            {
                replacement = new GraphCostPath<TGraphKey, TNodeKey, TEdgeKey, TCost>(path, cost);
            }
            catch (Exception primary)
            {
                path.Discard();
                GraphReadCleanup.Throw(GraphReadCleanup.Release(_execution, path.Count, primary));

                throw;
            }

            var old = Candidate;
            Candidate = replacement;
            _reservations += path.Count;

            if (old is not null)
            {
                old.Path.Discard();
                _reservations -= old.Count;
                var failure = GraphReadCleanup.Release(_execution, old.Count, null);
                CleanupFailed |= failure is not null;
                GraphReadCleanup.Throw(failure);
            }
        }
    }
}
