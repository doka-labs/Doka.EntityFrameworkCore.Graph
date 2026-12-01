namespace Doka.Graph;

internal sealed partial class GraphCostTraversal<TGraphKey, TNodeKey, TEdgeKey, TCost, TExact, TArithmetic>
{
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
