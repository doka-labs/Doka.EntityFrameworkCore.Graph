namespace Doka.Graph;

internal sealed partial class GraphJourneyTraversal<TGraphKey, TNodeKey, TEdgeKey>
{
    /// <summary>Owns one independently reconstructed incumbent, including old/new replacement overlap.</summary>
    private sealed class OutputOwner
    {
        private readonly GraphExecutionScope _execution;
        private readonly GraphReference<TGraphKey> _graph;
        private readonly GraphJourneyRequest _request;
        private long _reservations;

        private GraphJourneyStateStore<TNodeKey, TEdgeKey>? _state;

        public OutputOwner(
            GraphReference<TGraphKey> graph,
            GraphJourneyRequest request,
            GraphExecutionScope execution
        )
        {
            _graph = graph;
            _request = request;
            _execution = execution;
        }

        internal GraphJourney<TGraphKey, TNodeKey, TEdgeKey>? Candidate { get; private set; }

        internal bool CleanupFailed { get; private set; }

        internal void Bind(
            GraphJourneyStateStore<TNodeKey, TEdgeKey> state
        ) => _state = state;

        internal void Zero(
            TNodeKey node
        ) => Candidate = new GraphJourney<TGraphKey, TNodeKey, TEdgeKey>(
            new NodeReference<TGraphKey, TNodeKey>(_graph, node),
            _request.ReferenceTimeUtc,
            []);

        internal void Prepare(
            int index
        )
        {
            var state = _state ?? throw new InvalidOperationException("Timed reconstruction has no state owner.");

            if (Candidate is { } prior)
            {
                var primary = _request.Objective is GraphJourneyObjective.Fastest
                    ? state.Borrow(index)
                        .Arrival
                    - state.Borrow(index)
                        .FirstDeparture
                    : state.Borrow(index)
                        .Arrival;

                var priorPrimary = _request.Objective is GraphJourneyObjective.Fastest
                    ? prior.Duration.Ticks
                    : prior.ArrivalUtc.Ticks;

                if (primary == priorPrimary
                    && state.Borrow(index)
                        .Hops
                    == prior.Count)
                {
                    return;
                }
            }

            var replacement = GraphJourneyReconstruction.Create(
                _graph,
                state,
                index,
                _request.ReferenceTimeUtc,
                _execution);

            var old = Candidate;
            Candidate = replacement;
            _reservations += replacement.Count;

            if (old is not null)
            {
                _execution.Observations?.RecordWork(GraphObservationMetric.OutputStepsCleared, old.Count);
                old.Discard();
                _reservations -= old.Count;
                var failure = GraphReadCleanup.Release(_execution, old.Count, null, GraphRetainedRole.TimedOutputStep);
                CleanupFailed |= failure is not null;
                GraphReadCleanup.Throw(failure);
            }
        }

        internal Exception? Close(
            bool transfer,
            Exception? primary
        )
        {
            if (!transfer)
            {
                if (Candidate is { } discarded)
                {
                    _execution.Observations?.RecordWork(GraphObservationMetric.OutputStepsCleared, discarded.Count);
                    discarded.Discard();
                }

                Candidate = null;
            }

            var count = _reservations;
            _reservations = 0;
            var failure = GraphReadCleanup.Release(_execution, count, primary, GraphRetainedRole.TimedOutputStep);
            CleanupFailed |= !ReferenceEquals(primary, failure);

            if (CleanupFailed)
            {
                if (Candidate is { } discarded)
                {
                    _execution.Observations?.RecordWork(GraphObservationMetric.OutputStepsCleared, discarded.Count);
                    discarded.Discard();
                }

                Candidate = null;
            }

            return failure;
        }
    }
}
