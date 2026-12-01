namespace Doka.Graph;

internal sealed partial class GraphJourneySearch<TGraphKey, TNodeKey, TEdgeKey>
{
    private sealed class IntervalWork : GraphJourneyWork<TNodeKey, TEdgeKey>
    {
        private readonly GraphJourneyDiagnostics? _diagnostics;
        private readonly GraphJourneyReduction _reductions;
        private readonly GraphJourneyRequest _request;
        private GraphJourneyTickInterval? _continuation;
        private GraphJourneyDepartureInterval<TNodeKey, TEdgeKey> _interval;

        internal IntervalWork(
            GraphExecutionScope execution,
            GraphJourneyStateStore<TNodeKey, TEdgeKey> state,
            int parent,
            GraphJourneyPriority priority,
            in GraphJourneyDepartureInterval<TNodeKey, TEdgeKey> interval,
            GraphJourneyRequest request,
            GraphJourneyDiagnostics? diagnostics,
            GraphJourneyReduction reductions
        ) : base(execution, state, parent, priority, GraphRetainedRole.IntervalWork)
        {
            _interval = interval;
            Execution.Observations?.ChangeCapacity(GraphObservationStorage.SelectedIntervals, 0, 1);
            _request = request;
            _diagnostics = diagnostics;
            _reductions = reductions;
        }

        internal ref readonly GraphJourneyDepartureInterval<TNodeKey, TEdgeKey> Interval => ref _interval;

        internal long Endpoint { get; private set; }

        internal bool NeedsPreparation { get; private set; }

        internal bool HasContinuationEvidence => _continuation is { } known
            && known.Contains(
                GraphJourneyTickIntervals.BestEndpoint(
                    _interval.Range,
                    _interval.Duration,
                    State.Borrow(Parent)
                        .IsInitial
                    && _request.Objective is GraphJourneyObjective.Fastest,
                    Execution.Observations));

        protected override ValueTask<Exception?> CloseAsync(
            Exception? primary
        )
        {
            Execution.Observations?.ChangeCapacity(GraphObservationStorage.SelectedIntervals, 1, 0);

            return ValueTask.FromResult(primary);
        }

        internal void RestrictContinuation(
            GraphJourneyTickInterval allowed
        )
        {
            var endpoint = GraphJourneyTickIntervals.BestEndpoint(
                _interval.Range,
                _interval.Duration,
                State.Borrow(Parent)
                    .IsInitial
                && _request.Objective is GraphJourneyObjective.Fastest,
                Execution.Observations);

            _interval = _interval with
            {
                Range = endpoint == _interval.Range.First
                    ? new GraphJourneyTickInterval(allowed.First, _interval.Range.Last)
                    : new GraphJourneyTickInterval(_interval.Range.First, allowed.Last),
            };

            _continuation = allowed;
        }

        /// <summary>Consumes the fused credit once; independently prepared endpoints acquire here.</summary>
        internal void Prepare(
            bool acquire
        )
        {
            if (acquire)
            {
                Execution.AcquireTransition();
            }

            Endpoint = GraphJourneyTickIntervals.BestEndpoint(
                _interval.Range,
                _interval.Duration,
                State.Borrow(Parent)
                    .IsInitial
                && _request.Objective is GraphJourneyObjective.Fastest,
                Execution.Observations);

            var arrival = Endpoint
                + GraphDurationArithmetic.EvaluateTicks(
                    _interval.Duration.Function,
                    Endpoint,
                    _interval.Duration.OriginShift);

            var first = State.Borrow(Parent)
                .IsInitial
                ? Endpoint
                : State.Borrow(Parent)
                    .FirstDeparture;

            var primary = _request.Objective is GraphJourneyObjective.Fastest
                ? arrival - first
                : arrival;

            var hops = State.Borrow(Parent)
                .Hops;

            if (hops == long.MaxValue)
            {
                throw new GraphJourneyException(GraphJourneyFailureReason.WitnessNotRepresentable);
            }

            Priority = new GraphJourneyPriority(primary, hops + 1);
            NeedsPreparation = false;
        }

        internal bool Advance()
        {
            var first = _interval.Range.First;
            var last = _interval.Range.Last;
            var consumedFirst = Endpoint == first;

            if ((_reductions & GraphJourneyReduction.R3) != 0
                && !State.Borrow(Parent)
                    .IsInitial
                && _request.MaximumTotalWait is null)
            {
                var arrival = Endpoint
                    + GraphDurationArithmetic.EvaluateTicks(
                        _interval.Duration.Function,
                        Endpoint,
                        _interval.Duration.OriginShift);

                var plateau = GraphJourneyTickIntervals.Solve(
                    _interval.Range,
                    _interval.Duration,
                    new GraphJourneyTemporalRange(arrival, arrival + 1),
                    observations: Execution.Observations);

                if (plateau is { } equal)
                {
                    if (consumedFirst)
                    {
                        first = equal.Last + 1;
                    }
                    else
                    {
                        last = equal.First - 1;
                    }

                    if (_diagnostics is not null)
                    {
                        _diagnostics.Plateaus++;
                    }
                }
            }
            else if (consumedFirst)
            {
                first++;
            }
            else
            {
                last--;
            }

            if (first > last)
            {
                return false;
            }

            _interval = _interval with { Range = new GraphJourneyTickInterval(first, last) };

            // WHY: The consumed minimum is still a safe lower bound. Defer a new examination until needed;
            // an independent source EOF may complete the incumbent proof without another endpoint.
            NeedsPreparation = true;

            return true;
        }
    }
}
