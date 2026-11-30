namespace Doka.Graph;

// WHY: Release awaits owned asynchronous resources, such as readers, enumerators, sessions or cleanup commands, and
// keeps original and cleanup failures in order; a synchronous Dispose would have to block on that work, so the type
// offers only DisposeAsync.
/// <summary>Runs one exact lifted best-first engine, with only qualified reductions varied for comparison.</summary>
internal sealed class GraphJourneySearch<TGraphKey, TNodeKey, TEdgeKey> : IAsyncDisposable
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    private readonly GraphJourneyAgenda<TNodeKey, TEdgeKey> _agenda;
    private readonly GraphJourneyRangeObligations _boundaries;
    private readonly GraphJourneyDiagnostics? _diagnostics;
    private readonly GraphTraversalDirection _direction;
    private readonly GraphExecutionScope _execution;
    private readonly GraphJourneyReduction _reductions;
    private readonly GraphJourneyRequest _request;
    private readonly IGraphJourneyReadSource<TGraphKey, TNodeKey, TEdgeKey> _source;
    private readonly TNodeKey _target;
    private readonly bool _translation;
    private int _best = -1;
    private Action<int>? _candidateChanged;
    private bool _cleanupFailed;
    private BigInteger? _targetArrivalFloor;
    private bool _targetArrivalQualificationAttempted;

    internal GraphJourneySearch(
        IGraphJourneyReadSource<TGraphKey, TNodeKey, TEdgeKey> source,
        TNodeKey target,
        GraphJourneyRequest request,
        GraphTraversalDirection direction,
        GraphExecutionScope execution,
        GraphJourneyReduction reductions,
        GraphJourneyDiagnostics? diagnostics
    )
    {
        _source = source;
        _target = target;
        _request = request;
        _direction = direction;
        _execution = execution;
        _reductions = reductions;
        _diagnostics = diagnostics;
        _translation = (reductions & GraphJourneyReduction.R4) != 0 && source.IsTimeTranslationInvariant;

        diagnostics?.TranslationUsed = _translation;

        State = new GraphJourneyStateStore<TNodeKey, TEdgeKey>(
            execution,
            source.NodeComparer,
            request,
            reductions,
            _translation,
            diagnostics);

        _agenda = new GraphJourneyAgenda<TNodeKey, TEdgeKey>(
            execution,
            request.Objective is GraphJourneyObjective.EarliestArrival or GraphJourneyObjective.Fastest,
            diagnostics);

        _boundaries = new GraphJourneyRangeObligations(execution);
    }

    private bool TargetArrivalExcluded => _targetArrivalFloor is { } floor
        && floor > (_request.LatestArrivalUtc?.Ticks ?? DateTime.MaxValue.Ticks);

    internal GraphJourneyStateStore<TNodeKey, TEdgeKey> State { get; }

    internal bool CleanupFailed => _cleanupFailed || State.CleanupFailed || _agenda.CleanupFailed;

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        State.ObserveOwnership(GraphJourneyOwnershipBoundary.BeforeCleanup);
        var failure = await GraphReadCleanup
            .CaptureAsync(_agenda, null)
            .ConfigureAwait(false);

        if (_best >= 0)
        {
            failure = State.CaptureRelease(_best, failure);
            _best = -1;
            failure = GraphReadCleanup.Release(_execution, 1, failure, GraphRetainedRole.IncumbentAlias);
        }

        failure = GraphReadCleanup.Capture(_boundaries, failure);
        failure = GraphReadCleanup.Capture(State, failure);
        _cleanupFailed |= failure is not null;
        GraphReadCleanup.Throw(failure);
    }

    internal async ValueTask<int> RunAsync(
        GraphJourneyNodeFacts<TNodeKey> start,
        Action<int>? candidateChanged,
        CancellationToken cancellationToken
    )
    {
        _candidateChanged = candidateChanged;

        var initial = State.Initial(start);
        Exception? seedFailure = null;

        try
        {
            await AddAsync(new StateWork(_execution, State, initial, Priority(initial)), cancellationToken)
                .ConfigureAwait(false);

            if (_diagnostics is not null)
            {
                _diagnostics.Seeds++;
            }
        }
        catch (Exception primary)
        {
            seedFailure = primary;
        }

        GraphReadCleanup.Throw(State.CaptureRelease(initial, seedFailure));

        while (true)
        {
            _execution.Checkpoint(cancellationToken);
            State.ObserveOwnership(GraphJourneyOwnershipBoundary.Published);

            if (TargetArrivalExcluded)
            {
                // WHY: A complete negative incoming proof excludes every nonempty journey in the
                // requested domain. The traversal already handled zero-edge membership and usability.
                return -1;
            }

            var minimum = _agenda.Minimum;
            var optimize = _request.Objective is GraphJourneyObjective.EarliestArrival or GraphJourneyObjective.Fastest;

            if (_best >= 0
                && (!optimize
                    || ((minimum is null
                            || Priority(_best)
                                .CompareTo(minimum.Value)
                            <= 0)
                        && (_boundaries.Minimum is null
                            || Priority(_best)
                                .CompareTo(_boundaries.Minimum.Value)
                            <= 0))))
            {
                return _best;
            }

            if (optimize
                && _boundaries.Minimum is { } boundary
                && (minimum is null || boundary.CompareTo(minimum.Value) < 0))
            {
                _boundaries.Throw();
            }

            var work = _agenda.Pop();

            if (work is null)
            {
                _boundaries.Throw();

                return -1;
            }

            var more = false;

            if (State.IsCurrent(work.Parent))
            {
                more = work switch
                {
                    StateWork state => await ExpandAsync(state, cancellationToken)
                        .ConfigureAwait(false),
                    DiscoveryWork discovery => await DiscoverAsync(discovery, cancellationToken)
                        .ConfigureAwait(false),
                    GraphJourneyDepartureCursor<TNodeKey, TEdgeKey> departure
                        => await PrepareAsync(departure, cancellationToken)
                            .ConfigureAwait(false),
                    IntervalWork interval => await TraverseAsync(interval, cancellationToken)
                        .ConfigureAwait(false),
                    GraphJourneyWideWork<TNodeKey, TEdgeKey> wide
                        => await wide
                            .ReadAsync(cancellationToken)
                            .ConfigureAwait(false),
                    _ => throw new InvalidOperationException("The journey agenda contains an unknown work owner."),
                };
            }

            if (more)
            {
                ClampPriority(work);
                _agenda.Requeue();
            }
            else
            {
                await _agenda
                    .CompleteAsync()
                    .ConfigureAwait(false);
            }
        }
    }

    private async ValueTask<bool> ExpandAsync(
        StateWork work,
        CancellationToken cancellationToken
    )
    {
        _execution.Checkpoint(cancellationToken);

        if (!State.Borrow(work.Parent)
                .IsInitial
            && _source.NodeComparer.Equals(
                State.Borrow(work.Parent)
                    .Node.Inspection.CanonicalKey,
                _target))
        {
            Candidate(work.Parent);

            return false;
        }

        if (_diagnostics is not null)
        {
            _diagnostics.Expanded++;
        }

        await AddAsync(
                new DiscoveryWork(
                    _source,
                    _direction,
                    _execution,
                    State,
                    work.Parent,
                    Lower(work.Parent),
                    _diagnostics),
                cancellationToken)
            .ConfigureAwait(false);

        return false;
    }

    private async ValueTask<bool> DiscoverAsync(
        DiscoveryWork work,
        CancellationToken cancellationToken
    )
    {
        if (!await work
            .MoveNextAsync(cancellationToken)
            .ConfigureAwait(false))
        {
            return false;
        }

        await QualifyTargetArrivalAsync(work, cancellationToken)
            .ConfigureAwait(false);

        if (TargetArrivalExcluded)
        {
            return false;
        }

        var departure = new GraphJourneyDepartureCursor<TNodeKey, TEdgeKey>(
            _execution,
            State,
            work.Parent,
            Lower(work.Parent),
            in work.Current,
            _request,
            _source.Rules,
            _source.NodeComparer,
            _direction,
            _target,
            _boundaries,
            _diagnostics,
            _translation);

        await AddAsync(departure, cancellationToken)
            .ConfigureAwait(false);

        return true;
    }

    private async ValueTask QualifyTargetArrivalAsync(
        DiscoveryWork work,
        CancellationToken cancellationToken
    )
    {
        if (_targetArrivalQualificationAttempted
            || (_reductions & GraphJourneyReduction.R6) == 0
            || _request.StartMode is not GraphJourneyStartMode.AtOrAfter
            || _request.Objective is not GraphJourneyObjective.EarliestArrival
            || !State.Borrow(work.Parent)
                .IsInitial)
        {
            return;
        }

        var arc = work.Current.Arc;

        if (!arc.IsNodeAdmitted
            || !arc.IsEdgeAdmitted
            || _source.NodeComparer.Equals(arc.Neighbor, _target))
        {
            return;
        }

        _targetArrivalQualificationAttempted = true;

        if (_source.IsTimeTranslationInvariant)
        {
            return;
        }

        var floor = await GraphJourneyContinuation
            .EarliestTargetArrivalAsync(
                _source,
                _target,
                _request.ReferenceTimeUtc.Ticks,
                _request.LatestArrivalUtc?.Ticks ?? DateTime.MaxValue.Ticks,
                _direction,
                _execution,
                _diagnostics,
                cancellationToken)
            .ConfigureAwait(false);

        if (floor > _request.ReferenceTimeUtc.Ticks)
        {
            BigInteger qualified = floor;

            if (floor <= (_request.LatestArrivalUtc?.Ticks ?? DateTime.MaxValue.Ticks))
            {
                _agenda.RaiseArrivalFloor(qualified);
            }

            _targetArrivalFloor = qualified;
        }
    }

    private async ValueTask<bool> PrepareAsync(
        GraphJourneyDepartureCursor<TNodeKey, TEdgeKey> cursor,
        CancellationToken cancellationToken
    )
    {
        var result = await cursor
            .ReadAsync(cancellationToken)
            .ConfigureAwait(false);

        if (result is GraphJourneyDepartureProgress.Completed)
        {
            return false;
        }

        if (result is GraphJourneyDepartureProgress.Wide)
        {
            await AddAsync(cursor.TakeWide(), cancellationToken)
                .ConfigureAwait(false);
        }

        if (result is GraphJourneyDepartureProgress.Interval)
        {
            var interval = new IntervalWork(
                _execution,
                State,
                cursor.Parent,
                cursor.Priority,
                in cursor.Current,
                _request,
                _diagnostics,
                _reductions);

            Exception? failure = null;

            try
            {
                interval.Prepare(false);
                ClampPriority(interval);
                _agenda.Add(interval);
            }
            catch (Exception primary)
            {
                failure = await GraphReadCleanup
                    .CaptureAsync(interval, primary)
                    .ConfigureAwait(false);
            }

            failure = cursor.ConsumeCurrent(failure);
            GraphReadCleanup.Throw(failure);
        }

        return true;
    }

    private async ValueTask<bool> TraverseAsync(
        IntervalWork work,
        CancellationToken cancellationToken
    )
    {
        if (work.NeedsPreparation)
        {
            work.Prepare(true);
        }

        ClampPriority(work);

        var index = Submit(work, out var remainingDominated);

        if (index >= 0)
        {
            Exception? failure = null;

            try
            {
                await AddAsync(new StateWork(_execution, State, index, Priority(index)), cancellationToken)
                    .ConfigureAwait(false);

                State.Prune(index);

                if (_source.NodeComparer.Equals(
                    State.Borrow(index)
                        .Node.Inspection.CanonicalKey,
                    _target))
                {
                    Candidate(index);
                }
            }
            catch (Exception primary)
            {
                failure = primary;
            }

            GraphReadCleanup.Throw(State.CaptureRelease(index, failure));
        }

        // WHY: R2 must retire the deferred family, not just its generated labels. A feasible
        // endpoint rejected by TryAdd already has an equivalent or simulating retained prefix;
        // continuation simulation composes, so its family proof remains valid as well.
        if (remainingDominated)
        {
            return false;
        }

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

        var continuation = await GraphJourneyContinuation
            .FindAsync(
                _source,
                next.Inspection.CanonicalKey,
                work.Interval.Range,
                work.Interval.Duration,
                State.Borrow(work.Parent)
                    .IsInitial
                && _request.Objective is GraphJourneyObjective.Fastest,
                _direction,
                _execution,
                _diagnostics,
                earliestAvailabilityPrefix: false,
                cancellationToken)
            .ConfigureAwait(false);

        if (continuation is not { } allowed)
        {
            return false;
        }

        work.RestrictContinuation(allowed);

        return true;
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
    private async ValueTask AddAsync(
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

    private sealed class DiscoveryWork : GraphJourneyWork<TNodeKey, TEdgeKey>
    {
        private readonly GraphJourneyDiagnostics? _diagnostics;
        private readonly GraphTraversalDirection _direction;
        private readonly IGraphJourneyReadSource<TGraphKey, TNodeKey, TEdgeKey> _source;
        private GraphJourneyEdgeBatch<TNodeKey, TEdgeKey>? _batch;
        private IGraphJourneyEdgeCursor<TNodeKey, TEdgeKey>? _cursor;
        private int _position;
        private bool _reserved;

        internal DiscoveryWork(
            IGraphJourneyReadSource<TGraphKey, TNodeKey, TEdgeKey> source,
            GraphTraversalDirection direction,
            GraphExecutionScope execution,
            GraphJourneyStateStore<TNodeKey, TEdgeKey> state,
            int parent,
            GraphJourneyPriority priority,
            GraphJourneyDiagnostics? diagnostics
        ) : base(execution, state, parent, priority, GraphRetainedRole.DiscoveryWork)
        {
            _source = source;
            _direction = direction;
            _diagnostics = diagnostics;
        }

        internal ref readonly GraphJourneyEdgeFacts<TNodeKey, TEdgeKey> Current => ref _batch![_position - 1];

        internal async ValueTask<bool> MoveNextAsync(
            CancellationToken cancellationToken
        )
        {
            if (_cursor is null)
            {
                Execution.Retain(1, GraphRetainedRole.SourceCursor);
                _reserved = true;
                Execution.Observations?.RecordWork(GraphObservationMetric.EdgeSourceOpens);
                _cursor = await _source
                    .OpenJourneyEdgesAsync(
                        State.Borrow(Parent)
                            .Node.Inspection.CanonicalKey,
                        _direction,
                        Execution,
                        cancellationToken)
                    .ConfigureAwait(false);
            }

            while (true)
            {
                Execution.Checkpoint(cancellationToken);

                if (_batch is not null
                    && _position < _batch.Count)
                {
                    _position++;

                    return true;
                }

                var previous = _batch;
                _batch = null;
                var cleanup = GraphReadCleanup.Capture(previous, null);
                NoteCleanupFailure(cleanup is not null);
                GraphReadCleanup.Throw(cleanup);
                _position = 0;
                Execution.Observations?.RecordWork(GraphObservationMetric.EdgeSourceReads);
                _batch = await _cursor
                    .ReadAsync(cancellationToken)
                    .ConfigureAwait(false);

                Execution.Observations?.RecordWork(
                    _batch is null
                        ? GraphObservationMetric.EdgeSourceEofs
                        : GraphObservationMetric.EdgeRowsReturned,
                    _batch?.Count ?? 1);

                if (_diagnostics is not null)
                {
                    _diagnostics.SourceReads++;
                }

                if (_batch is null)
                {
                    return false;
                }
            }
        }

        protected override async ValueTask<Exception?> CloseAsync(
            Exception? primary
        )
        {
            primary = GraphReadCleanup.Capture(_batch, primary);
            _batch = null;
            if (_cursor is not null)
            {
                Execution.Observations?.RecordWork(GraphObservationMetric.CursorCleanups);
            }

            primary = await GraphReadCleanup
                .CaptureAsync(_cursor, primary)
                .ConfigureAwait(false);

            _cursor = null;

            if (_reserved)
            {
                _reserved = false;
                primary = GraphReadCleanup.Release(Execution, 1, primary, GraphRetainedRole.SourceCursor);
            }

            return primary;
        }
    }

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
