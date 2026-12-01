namespace Doka.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
/// <summary>Runs the nonnegative exact reference with independently queued immutable label versions.</summary>
internal static class DijkstraSearch
{
    /// <summary>Proves minimum exact cost and then hops after complete nonnegative qualification.</summary>
    internal static async ValueTask<int> RunAsync<TGraphKey, TNodeKey, TEdgeKey, TCost, TExact, TArithmetic>(
        IGraphCostReadSource<TGraphKey, TNodeKey, TEdgeKey, TCost> source,
        TNodeKey start,
        TNodeKey target,
        GraphTraversalDirection direction,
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
        state.Seed(start, true);

        while (state.BeginExpansion(out var parent))
        {
            execution.Checkpoint(cancellationToken);

            if (!state.IsCurrent(parent))
            {
                state.EndExpansion();

                continue;
            }

            if (source.NodeComparer.Equals(state.Node(parent), target))
            {
                return parent;
            }

            var expansion = new GraphCostExpansion<TGraphKey, TNodeKey, TEdgeKey, TCost>(execution);
            Exception? failure = null;

            try
            {
                await expansion
                    .OpenAsync(source, state.Node(parent), direction, cancellationToken)
                    .ConfigureAwait(false);

                while (await expansion
                        .ReadAsync(cancellationToken)
                        .ConfigureAwait(false) is { } batch)
                {
                    ExamineBatch(
                        source,
                        state,
                        parent,
                        target,
                        direction,
                        batch,
                        execution,
                        candidateChanged);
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
            state.EndExpansion();

            if (source is IGraphEdgePrefetchSource<TNodeKey> { IsPrefetchEnabled: true } prefetch)
            {
                await prefetch
                    .PrefetchEdgesAsync(state.UpcomingNodes(), direction, execution, cancellationToken)
                    .ConfigureAwait(false);
            }
        }

        execution.Checkpoint(cancellationToken);

        return -1;
    }

    /// <summary>Examines borrowed rows synchronously, so no span or row reference crosses asynchronous IO.</summary>
    private static void ExamineBatch<TGraphKey, TNodeKey, TEdgeKey, TCost, TExact, TArithmetic>(
        IGraphCostReadSource<TGraphKey, TNodeKey, TEdgeKey, TCost> source,
        GraphWeightedState<TNodeKey, TEdgeKey, TCost, TExact, TArithmetic> state,
        int parent,
        TNodeKey target,
        GraphTraversalDirection direction,
        GraphCostEdgeBatch<TNodeKey, TEdgeKey, TCost> batch,
        GraphExecutionScope execution,
        Action<int>? candidateChanged
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
        where TCost : struct
        where TExact : struct
        where TArithmetic : struct, IGraphCostArithmetic<TCost, TExact>
    {
        for (var row = 0; row < batch.Count; row++)
        {
            ref readonly var projection = ref batch[row];

            if (!GraphArcRules.Admit(
                source.Rules,
                source.NodeComparer,
                state.Node(parent),
                direction,
                in projection.Structural,
                execution))
            {
                continue;
            }

            var cost = GraphCostRules.Cost<TNodeKey, TEdgeKey, TCost, TExact, TArithmetic>(in projection, true);
            var index = state.Improve(parent, in projection, cost, true);

            if (index >= 0
                && source.NodeComparer.Equals(projection.Structural.Neighbor, target))
            {
                candidateChanged?.Invoke(index);
            }
        }
    }
}
