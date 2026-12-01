namespace Doka.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
/// <summary>Runs completed-round signed relaxation inside a proved target-relevance relation.</summary>
internal static class BellmanFordSearch
{
    /// <summary>
    /// Returns a finite winner index, minus one for NoRoute, or minus two for a relevant negative cycle.
    /// </summary>
    internal static async ValueTask<int> RunAsync<TGraphKey, TNodeKey, TEdgeKey, TCost, TExact, TArithmetic>(
        IGraphCostReadSource<TGraphKey, TNodeKey, TEdgeKey, TCost> source,
        TNodeKey start,
        TNodeKey target,
        GraphTraversalDirection direction,
        GraphTargetRelevance<TGraphKey, TNodeKey, TEdgeKey> relevance,
        GraphExecutionScope execution,
        GraphWeightedState<TNodeKey, TEdgeKey, TCost, TExact, TArithmetic> state,
        Action<int>? candidateChanged,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
        where TCost : struct
        where TExact : struct
        where TArithmetic : struct, IGraphCostArithmetic<TCost, TExact>
    {
        if (!relevance.Contains(start))
        {
            return -1;
        }

        var seed = state.Seed(start, false);

        if (source.NodeComparer.Equals(start, target))
        {
            candidateChanged?.Invoke(seed);
        }

        for (var round = 1; round < relevance.Count; round++)
        {
            execution.Checkpoint(cancellationToken);
            state.BeginRound();
            var changed = await ScanAsync(
                    source,
                    target,
                    direction,
                    relevance,
                    execution,
                    state,
                    candidateChanged,
                    false,
                    cancellationToken)
                .ConfigureAwait(false);

            state.CompleteRound();

            if (!changed)
            {
                return state.TryCurrent(target, out var fixedPoint)
                    ? fixedPoint
                    : -1;
            }
        }

        return true switch
        {
            _ when await ScanAsync(
                    source,
                    target,
                    direction,
                    relevance,
                    execution,
                    state,
                    null,
                    true,
                    cancellationToken)
                .ConfigureAwait(false) => -2,
            _ when state.TryCurrent(target, out var winner) => winner,
            _ => -1,
        };
    }

    /// <summary>
    /// Reads only completed input labels; a cycle probe tests strict cost improvement rather than hops.
    /// </summary>
    private static async ValueTask<bool> ScanAsync<
        TGraphKey, TNodeKey, TEdgeKey, TCost, TExact, TArithmetic>(
        IGraphCostReadSource<TGraphKey, TNodeKey, TEdgeKey, TCost> source,
        TNodeKey target,
        GraphTraversalDirection direction,
        GraphTargetRelevance<TGraphKey, TNodeKey, TEdgeKey> relevance,
        GraphExecutionScope execution,
        GraphWeightedState<TNodeKey, TEdgeKey, TCost, TExact, TArithmetic> state,
        Action<int>? candidateChanged,
        bool cycleProbe,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
        where TCost : struct
        where TExact : struct
        where TArithmetic : struct, IGraphCostArithmetic<TCost, TExact>
    {
        var changed = false;

        foreach (var entry in state.Current)
        {
            execution.Checkpoint(cancellationToken);
            var expansion = new GraphCostExpansion<TGraphKey, TNodeKey, TEdgeKey, TCost>(execution);
            Exception? failure = null;

            try
            {
                await expansion
                    .OpenAsync(source, entry.Key, direction, cancellationToken)
                    .ConfigureAwait(false);

                while (await expansion
                        .ReadAsync(cancellationToken)
                        .ConfigureAwait(false) is { } batch)
                {
                    changed |= ExamineBatch(
                        source,
                        target,
                        direction,
                        relevance,
                        execution,
                        state,
                        entry.Value,
                        batch,
                        candidateChanged,
                        cycleProbe);

                    if (changed && cycleProbe)
                    {
                        break;
                    }
                }
            }
            catch (Exception primary)
            {
                failure = primary;
            }

            failure = await expansion
                .CloseAsync(failure)
                .ConfigureAwait(false);

            state.NoteCleanupFailure(expansion.CleanupFailed);
            GraphReadCleanup.Throw(failure);

            if (changed && cycleProbe)
            {
                return true;
            }
        }

        return changed;
    }

    /// <summary>Shares admission and typed cost rules before a round update or strict negative-cycle proof.</summary>
    private static bool ExamineBatch<TGraphKey, TNodeKey, TEdgeKey, TCost, TExact, TArithmetic>(
        IGraphCostReadSource<TGraphKey, TNodeKey, TEdgeKey, TCost> source,
        TNodeKey target,
        GraphTraversalDirection direction,
        GraphTargetRelevance<TGraphKey, TNodeKey, TEdgeKey> relevance,
        GraphExecutionScope execution,
        GraphWeightedState<TNodeKey, TEdgeKey, TCost, TExact, TArithmetic> state,
        int parent,
        GraphCostEdgeBatch<TNodeKey, TEdgeKey, TCost> batch,
        Action<int>? candidateChanged,
        bool cycleProbe
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
        where TCost : struct
        where TExact : struct
        where TArithmetic : struct, IGraphCostArithmetic<TCost, TExact>
    {
        var changed = false;

        for (var row = 0; row < batch.Count; row++)
        {
            ref readonly var projection = ref batch[row];

            if (!GraphArcRules.Admit(
                    source.Rules,
                    source.NodeComparer,
                    state.Node(parent),
                    direction,
                    in projection.Structural,
                    execution)
                || !relevance.Contains(projection.Structural.Neighbor))
            {
                continue;
            }

            var cost = GraphCostRules.Cost<TNodeKey, TEdgeKey, TCost, TExact, TArithmetic>(in projection, false);

            if (cycleProbe)
            {
                if (!state.TryCurrent(projection.Structural.Neighbor, out var old)
                    || TArithmetic.Compare(TArithmetic.Add(state.Cost(parent), cost), state.Cost(old)) < 0)
                {
                    return true;
                }

                continue;
            }

            var index = state.Improve(parent, in projection, cost, false);
            changed |= index >= 0;

            if (index >= 0
                && source.NodeComparer.Equals(projection.Structural.Neighbor, target))
            {
                candidateChanged?.Invoke(index);
            }
        }

        return changed;
    }
}
