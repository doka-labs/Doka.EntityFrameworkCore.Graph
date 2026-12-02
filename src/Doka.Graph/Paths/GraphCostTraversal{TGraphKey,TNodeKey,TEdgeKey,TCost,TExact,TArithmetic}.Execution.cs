namespace Doka.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal sealed partial class GraphCostTraversal<TGraphKey, TNodeKey, TEdgeKey, TCost, TExact, TArithmetic>
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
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
        var execution = CreateExecution(start, target, direction, options, cancellationToken);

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

                var winner = true switch
                {
                    _ when signed
                        && (_strategy
                            & (GraphCostSearchStrategy.Worklist
                                | GraphCostSearchStrategy.IntegratedRelevance))
                        != 0 => await GraphWorklistCostSearch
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
                            .ConfigureAwait(false),
                    _ when signed => await BellmanFordSearch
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
                        .ConfigureAwait(false),
                    _ when (_strategy & GraphCostSearchStrategy.Bidirectional) != 0 => await
                        GraphBidirectionalCostSearch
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
                            .ConfigureAwait(false),
                    _ => await DijkstraSearch
                        .RunAsync(
                            _source,
                            canonicalStart,
                            canonicalTarget,
                            direction,
                            execution,
                            state,
                            candidateChanged,
                            cancellationToken)
                        .ConfigureAwait(false),
                };

                result.Outcome = SignedOutcome(output, winner);
            }

            execution.Checkpoint(cancellationToken);
            result.Proven = true;
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        Finish(
            result,
            execution,
            state,
            relevance,
            integratedRelevance,
            qualification,
            output,
            exploratory,
            failure,
            cancellationToken);

        return result;
    }

    private GraphExecutionScope CreateExecution(

        // WHY: The execution setup rejects a null start key before the caller searches from it.
        // ReSharper disable once ParameterOnlyUsedForPreconditionCheck.Local
        TNodeKey start,

        // WHY: The execution setup rejects a null target key before the caller searches toward it.
        // ReSharper disable once ParameterOnlyUsedForPreconditionCheck.Local
        TNodeKey target,

        // WHY: The execution setup admits only the forward and reverse directions the caller supports.
        // ReSharper disable once ParameterOnlyUsedForPreconditionCheck.Local
        GraphTraversalDirection direction,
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

        return new GraphExecutionScope(
            GraphQueryOptions.Resolve(options, _defaults, _hardLimits),
            _timeProvider,
            _diagnostics?.Observations,
            cancellationToken);
    }

    private static GraphSignedCostOutcome SignedOutcome(
        OutputOwner output,
        int winner
    )
    {
        if (winner >= 0)
        {
            output.PrepareWinner(winner);

            return GraphSignedCostOutcome.Found;
        }

        GraphReadCleanup.Throw(output.Close(false, null));

        return winner == -2
            ? GraphSignedCostOutcome.NoFiniteMinimum
            : GraphSignedCostOutcome.NoRoute;
    }

    /// <summary>Releases every search owner, then applies the exploratory budget-stop or rethrows.</summary>
    private static void Finish(
        RunResult result,
        GraphExecutionScope execution,
        GraphWeightedState<TNodeKey, TEdgeKey, TCost, TExact, TArithmetic>? state,
        GraphTargetRelevance<TGraphKey, TNodeKey, TEdgeKey>? relevance,
        GraphIntegratedCostRelevance<TGraphKey, TNodeKey, TEdgeKey>? integratedRelevance,
        GraphCostQualification? qualification,
        OutputOwner? output,
        bool exploratory,
        Exception? failure,
        CancellationToken cancellationToken
    )
    {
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
    }

    /// <summary>Stores fixed proof metadata rather than another growing search relation.</summary>
    private sealed class RunResult
    {
        internal GraphSignedCostOutcome Outcome = GraphSignedCostOutcome.NoRoute;
        internal GraphCostPath<TGraphKey, TNodeKey, TEdgeKey, TCost>? Path;
        internal bool Proven;
        internal GraphStopReason StopReason = GraphStopReason.Completed;
    }
}
