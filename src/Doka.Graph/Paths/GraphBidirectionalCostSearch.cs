namespace Doka.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
/// <summary>Proves static nonnegative pair optima with two exact cost/hop frontiers.</summary>
/// <remarks>Both directions use the same source view, admission, arithmetic and operation budget.</remarks>
internal static class GraphBidirectionalCostSearch
{
    /// <summary>Joins immutable original-edge witnesses after the minimum-frontier lower bound closes.</summary>
    internal static async ValueTask<int> RunAsync<TGraphKey, TNodeKey, TEdgeKey, TCost, TExact, TArithmetic>(
        IGraphCostReadSource<TGraphKey, TNodeKey, TEdgeKey, TCost> source,
        TNodeKey start,
        TNodeKey target,
        GraphTraversalDirection direction,
        GraphExecutionScope execution,
        GraphWeightedState<TNodeKey, TEdgeKey, TCost, TExact, TArithmetic> forward,
        Action<int>? candidateChanged,
        bool indexedFrontier,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
        where TCost : struct
        where TExact : struct
        where TArithmetic : struct, IGraphCostArithmetic<TCost, TExact>
    {
        var backward = new GraphWeightedState<TNodeKey, TEdgeKey, TCost, TExact, TArithmetic>(
            execution,
            source.NodeComparer,
            indexedFrontier);

        var meeting = new Meeting<TNodeKey, TEdgeKey, TCost, TExact, TArithmetic>(forward, backward, execution);
        var winner = -1;
        Exception? failure = null;

        try
        {
            Seed(source, start, target, forward, backward, meeting);

            var reverse = direction is GraphTraversalDirection.Forward
                ? GraphTraversalDirection.Reverse
                : GraphTraversalDirection.Forward;

            while (forward.TryPeekCurrent(out var front)
                && backward.TryPeekCurrent(out var back))
            {
                execution.Checkpoint(cancellationToken);
                var cost = TArithmetic.Add(forward.Cost(front), backward.Cost(back));
                var hops = checked(forward.Hops(front) + backward.Hops(back));

                // WHY: (cost,hops) is an ordered additive nonnegative weight. The sum of both
                // minimum open priorities bounds every not-yet-joined route, including zero-cost edges.
                if (meeting.IsClosedBy(cost, hops))
                {
                    break;
                }

                var takeForward = ForwardFirst(forward, front, backward, back);

                await ExpandAsync(
                        source,
                        takeForward
                            ? forward
                            : backward,
                        takeForward
                            ? backward
                            : forward,
                        takeForward
                            ? direction
                            : reverse,
                        takeForward,
                        meeting,
                        execution,
                        cancellationToken)
                    .ConfigureAwait(false);
            }

            winner = meeting.Complete();

            if (winner >= 0)
            {
                candidateChanged?.Invoke(winner);
            }

            execution.Checkpoint(cancellationToken);
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        var before = failure;
        failure = GraphReadCleanup.Capture(meeting, failure);
        failure = GraphReadCleanup.Capture(backward, failure);
        forward.NoteCleanupFailure(backward.CleanupFailed || !ReferenceEquals(before, failure));
        GraphReadCleanup.Throw(failure);

        return winner;
    }

    private static void Seed<TGraphKey, TNodeKey, TEdgeKey, TCost, TExact, TArithmetic>(
        IGraphCostReadSource<TGraphKey, TNodeKey, TEdgeKey, TCost> source,
        TNodeKey start,
        TNodeKey target,
        GraphWeightedState<TNodeKey, TEdgeKey, TCost, TExact, TArithmetic> forward,
        GraphWeightedState<TNodeKey, TEdgeKey, TCost, TExact, TArithmetic> backward,
        Meeting<TNodeKey, TEdgeKey, TCost, TExact, TArithmetic> meeting
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
        where TCost : struct
        where TExact : struct
        where TArithmetic : struct, IGraphCostArithmetic<TCost, TExact>
    {
        var first = forward.Seed(start, true);
        var last = backward.Seed(target, true);

        if (source.NodeComparer.Equals(start, target))
        {
            meeting.Offer(first, last);
        }
    }

    /// <summary>Expands the forward side when its minimum label does not exceed the backward one.</summary>
    private static bool ForwardFirst<TNodeKey, TEdgeKey, TCost, TExact, TArithmetic>(
        GraphWeightedState<TNodeKey, TEdgeKey, TCost, TExact, TArithmetic> forward,
        int front,
        GraphWeightedState<TNodeKey, TEdgeKey, TCost, TExact, TArithmetic> backward,
        int back
    )
        where TNodeKey : notnull
        where TEdgeKey : notnull
        where TCost : struct
        where TExact : struct
        where TArithmetic : struct, IGraphCostArithmetic<TCost, TExact>
        => GraphWeightedState<TNodeKey, TEdgeKey, TCost, TExact, TArithmetic>.Compare(
                forward.Cost(front),
                forward.Hops(front),
                backward.Cost(back),
                backward.Hops(back))
            <= 0;

    /// <summary>Expands one minimum label in its actual orientation and tests every improved meeting point.</summary>
    private static async Task ExpandAsync<TGraphKey, TNodeKey, TEdgeKey, TCost, TExact, TArithmetic>(
        IGraphCostReadSource<TGraphKey, TNodeKey, TEdgeKey, TCost> source,
        GraphWeightedState<TNodeKey, TEdgeKey, TCost, TExact, TArithmetic> state,
        GraphWeightedState<TNodeKey, TEdgeKey, TCost, TExact, TArithmetic> other,
        GraphTraversalDirection direction,
        bool forward,
        Meeting<TNodeKey, TEdgeKey, TCost, TExact, TArithmetic> meeting,
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
        where TCost : struct
        where TExact : struct
        where TArithmetic : struct, IGraphCostArithmetic<TCost, TExact>
    {
        if (!state.BeginExpansion(out var parent))
        {
            throw new InvalidOperationException("The inspected weighted frontier became empty.");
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

                    var cost = GraphCostRules.Cost<TNodeKey, TEdgeKey, TCost, TExact, TArithmetic>(
                        in projection,
                        true);

                    var improved = state.Improve(parent, in projection, cost, true);

                    if (improved >= 0
                        && other.TryCurrent(projection.Structural.Neighbor, out var opposite))
                    {
                        meeting.Offer(
                            forward
                                ? improved
                                : opposite,
                            forward
                                ? opposite
                                : improved);
                    }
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
        state.EndExpansion();

        if (source is IGraphEdgePrefetchSource<TNodeKey> { IsPrefetchEnabled: true } prefetch)
        {
            await prefetch
                .PrefetchEdgesAsync(state.UpcomingNodes(), direction, execution, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <summary>Owns two fixed label aliases rather than copying a complete route on each improvement.</summary>
    private sealed class Meeting<TNodeKey, TEdgeKey, TCost, TExact, TArithmetic> : IDisposable
        where TNodeKey : notnull
        where TEdgeKey : notnull
        where TCost : struct
        where TExact : struct
        where TArithmetic : struct, IGraphCostArithmetic<TCost, TExact>
    {
        private readonly GraphWeightedState<TNodeKey, TEdgeKey, TCost, TExact, TArithmetic> _backward;
        private readonly GraphExecutionScope _execution;
        private readonly GraphWeightedState<TNodeKey, TEdgeKey, TCost, TExact, TArithmetic> _forward;
        private TExact _cost;
        private int _first = -1;
        private long _hops;
        private int _last = -1;

        internal Meeting(
            GraphWeightedState<TNodeKey, TEdgeKey, TCost, TExact, TArithmetic> forward,
            GraphWeightedState<TNodeKey, TEdgeKey, TCost, TExact, TArithmetic> backward,
            GraphExecutionScope execution
        )
        {
            _forward = forward;
            _backward = backward;
            _execution = execution;
        }

        public void Dispose()
        {
            if (_first < 0)
            {
                return;
            }

            var first = _first;
            var last = _last;
            _first = -1;
            _last = -1;
            var failure = _forward.ReleaseLabel(first, null);
            failure = _backward.ReleaseLabel(last, failure);
            GraphReadCleanup.Throw(failure);
        }

        internal bool IsClosedBy(
            TExact cost,
            long hops
        ) => _first >= 0
            && GraphWeightedState<TNodeKey, TEdgeKey, TCost, TExact, TArithmetic>.Compare(
                cost,
                hops,
                _cost,
                _hops)
            >= 0;

        internal void Offer(
            int first,
            int last
        )
        {
            var cost = TArithmetic.Add(_forward.Cost(first), _backward.Cost(last));
            var hops = checked(_forward.Hops(first) + _backward.Hops(last));

            if (IsClosedBy(cost, hops))
            {
                return;
            }

            _forward.HoldLabel(first);

            try
            {
                _backward.HoldLabel(last);
            }
            catch (Exception primary)
            {
                GraphReadCleanup.Throw(_forward.ReleaseLabel(first, primary));

                throw;
            }

            var oldFirst = _first;
            var oldLast = _last;
            _first = first;
            _last = last;
            _cost = cost;
            _hops = hops;
            Exception? failure = null;

            if (oldFirst >= 0)
            {
                failure = _forward.ReleaseLabel(oldFirst, failure);
                failure = _backward.ReleaseLabel(oldLast, failure);
            }

            GraphReadCleanup.Throw(failure);
        }

        internal int Complete()
        {
            if (_first < 0)
            {
                return -1;
            }

            var result = _first;

            for (var suffix = _last; _backward.Parent(suffix) is var parent && parent >= 0; suffix = parent)
            {
                _execution.Checkpoint();
                var edgeCost = TArithmetic.Subtract(_backward.Cost(suffix), _backward.Cost(parent));
                result = _forward.AppendWitness(
                    result,
                    _backward.Node(parent),
                    _backward.Edge(suffix),
                    _backward.Kind(suffix),
                    !_backward.IsReversed(suffix),
                    edgeCost);
            }

            return result;
        }
    }
}
