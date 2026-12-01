namespace Doka.Graph;

internal sealed partial class GraphJourneySearch<TGraphKey, TNodeKey, TEdgeKey>
{
    /// <summary>
    /// Advances the interval and decides its continuation; null when the continuation needs a native proof.
    /// </summary>
    private bool? AdvanceDecision(
        IntervalWork work,
        int index
    )
    {
        if (_best >= 0
            && (_request.Objective is GraphJourneyObjective.Existence or GraphJourneyObjective.Any
                || (Priority(_best)
                        .CompareTo(work.Priority)
                    <= 0
                    && (_agenda.Minimum is null
                        || Priority(_best)
                            .CompareTo(_agenda.Minimum.Value)
                        <= 0)
                    && (_boundaries.Minimum is null
                        || Priority(_best)
                            .CompareTo(_boundaries.Minimum.Value)
                        <= 0))))
        {
            // WHY: Already-proved completion must not acquire an unrequested next departure.
            return false;
        }

        if (!work.Advance())
        {
            return false;
        }

        var next = work.Interval.Edge.Target;

        if (index < 0
            || (_reductions & GraphJourneyReduction.R5) == 0
            || _request.WaitMode is not GraphJourneyWaitMode.Forbidden
            || _source.NodeComparer.Equals(next.Inspection.CanonicalKey, _target))
        {
            return true;
        }

        // WHY: A fixed positive transfer under forbidden waiting empties every ordinary visit's domain.
        if (next.MinimumTransfer is { Ticks: > 0 }
            && GraphJourneyAdmission.DepartureDomain(in State.Borrow(index), _request, _translation) is null)
        {
            return false;
        }

        if (next.MinimumTransfer is { Ticks: not 0 }
            || work.HasContinuationEvidence)
        {
            return true;
        }

        return null;
    }

    /// <summary>Keeps borrowed rows and payload views entirely inside one synchronous admission.</summary>
    private int Submit(
        IntervalWork work,
        out bool remainingDominated
    )
    {
        remainingDominated = false;
        ref readonly var row = ref work.Interval;
        var node = row.Edge.Target.Inspection;

        if (!node.Exists
            || !_source.NodeComparer.Equals(node.CanonicalKey, row.Edge.Arc.Neighbor))
        {
            throw new InvalidOperationException("A temporal projection has inconsistent canonical target membership.");
        }

        if (!GraphJourneyAdmission.Evaluate(
            in State.Borrow(work.Parent),
            _request,
            row.Edge,
            row.Duration,
            row.SourceWindow,
            row.EdgeWindow,
            row.TargetWindow,
            work.Endpoint,
            out var arrival,
            out var waiting))
        {
            return -1;
        }

        var first = State.Borrow(work.Parent)
            .IsInitial
            ? work.Endpoint
            : State.Borrow(work.Parent)
                .FirstDeparture;

        var total = State.Borrow(work.Parent)
                .TotalWait
            + waiting;

        var hops = Hops(work.Parent);
        var consumed = new GraphJourneyWitness<TNodeKey, TEdgeKey>(
            row.Edge.Target,
            arrival,
            first,
            total,
            hops,
            row.Edge.Arc.EdgeKey,
            row.Edge.Arc.Kind,
            row.Edge.Arc.IsReversed,
            work.Endpoint,
            false,
            row.TargetWindow.Known);

        remainingDominated = GraphJourneyDominance.DominatesInterval(
            in consumed,
            in State.Borrow(work.Parent),
            in row,
            _request,
            _reductions,
            _execution.Observations);

        return State.TryAdd(
            work.Parent,
            row.Edge,
            work.Endpoint,
            arrival,
            first,
            total,
            hops,
            row.TargetWindow.Domain,
            row.TargetWindow.Known);
    }

    /// <summary>Adopts live agenda work or completes its mandatory rejection cleanup before propagating
    /// failure.</summary>
    private async Task AddAsync(
        GraphJourneyWork<TNodeKey, TEdgeKey> work,
        CancellationToken cancellationToken
    )
    {
        try
        {
            // WHY: Rejected work already owns its parent; cancellation must enter the same
            // cleanup guard as failed agenda adoption so the new owner cannot leak.
            _execution.Checkpoint(cancellationToken);
            ClampPriority(work);
            _agenda.Add(work);
        }
        catch (Exception primary)
        {
            GraphReadCleanup.Throw(
                await GraphReadCleanup
                    .CaptureAsync(work, primary)
                    .ConfigureAwait(false));

            throw;
        }
    }

    private void ClampPriority(
        GraphJourneyWork<TNodeKey, TEdgeKey> work
    )
    {
        if (_targetArrivalFloor is { } floor
            && work.Priority.Primary < floor)
        {
            work.Priority = work.Priority with { Primary = floor };
        }
    }

    private void Candidate(
        int index
    )
    {
        if (_best >= 0
            && Priority(_best)
                .CompareTo(Priority(index))
            <= 0)
        {
            return;
        }

        _execution.Retain(1, GraphRetainedRole.IncumbentAlias);

        try
        {
            State.AddReference(index);
        }
        catch (Exception primary)
        {
            GraphReadCleanup.Throw(GraphReadCleanup.Release(_execution, 1, primary, GraphRetainedRole.IncumbentAlias));

            throw;
        }

        var old = _best;
        _best = index;

        if (old >= 0)
        {
            var failure = State.CaptureRelease(old, null);
            GraphReadCleanup.Throw(GraphReadCleanup.Release(_execution, 1, failure, GraphRetainedRole.IncumbentAlias));
        }

        _candidateChanged?.Invoke(index);
    }

    private GraphJourneyPriority Priority(
        int index
    )
    {
        ref readonly var value = ref State.Borrow(index);

        return new GraphJourneyPriority(
            _request.Objective is GraphJourneyObjective.Fastest
                ? value.Arrival - value.FirstDeparture
                : value.Arrival,
            value.Hops);
    }

    private GraphJourneyPriority Lower(
        int index
    )
    {
        var priority = Priority(index);

        return priority with { Hops = Hops(index) };
    }

    private long Hops(
        int index
    )
    {
        var hops = State.Borrow(index)
            .Hops;

        return hops == long.MaxValue
            ? throw new GraphJourneyException(GraphJourneyFailureReason.WitnessNotRepresentable)
            : hops + 1;
    }

    private sealed class StateWork : GraphJourneyWork<TNodeKey, TEdgeKey>
    {
        public StateWork(
            GraphExecutionScope execution,
            GraphJourneyStateStore<TNodeKey, TEdgeKey> state,
            int parent,
            GraphJourneyPriority priority
        )
            : base(execution, state, parent, priority, GraphRetainedRole.StateWork) { }
    }
}
