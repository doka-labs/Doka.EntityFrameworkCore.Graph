namespace Doka.Graph;

internal enum GraphJourneyDepartureProgress
{
    Pending,
    Interval,
    Wide,
    Completed,
}

/// <summary>Keeps true source provenance separate from the native interval its coverage actually proves.</summary>
internal readonly record struct GraphJourneyWindowEvidence(
    GraphJourneyTemporalRange Domain,
    GraphTickRange Known
);

/// <summary>Retains one proved departure family, not its future reachable labels.</summary>
internal readonly record struct GraphJourneyDepartureInterval<TNodeKey, TEdgeKey>(
    GraphJourneyTickInterval Range,
    GraphJourneyEdgeFacts<TNodeKey, TEdgeKey> Edge,
    GraphDurationContribution Duration,
    GraphJourneyWindowEvidence SourceWindow,
    GraphJourneyWindowEvidence EdgeWindow,
    GraphJourneyWindowEvidence TargetWindow
)
    where TNodeKey : notnull
    where TEdgeKey : notnull;

/// <summary>Advances bounded temporal proofs and hands off complete integer families with one-use credits.</summary>
internal sealed class GraphJourneyDepartureCursor<TNodeKey, TEdgeKey> : GraphJourneyWork<TNodeKey, TEdgeKey>
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    private const int BatchSize = 128;
    private readonly GraphJourneyRangeObligations _boundaries;
    private readonly IEqualityComparer<TNodeKey> _comparer;
    private readonly GraphJourneyDiagnostics? _diagnostics;
    private readonly GraphTraversalDirection _direction;
    private readonly List<GraphDurationContribution> _durations = [];
    private readonly GraphJourneyEdgeFacts<TNodeKey, TEdgeKey> _edge;
    private readonly List<GraphJourneyTemporalRange> _edgeWindows = [];
    private readonly List<GraphJourneyTemporalRange> _nodeWindows = [];
    private readonly GraphJourneyRequest _request;
    private readonly GraphRules _rules;
    private readonly TNodeKey _target;
    private readonly List<GraphJourneyTemporalRange> _targetWindows = [];
    private readonly bool _translation;
    private bool _analysisCharged;
    private bool _attemptAvailable;
    private GraphJourneyDepartureInterval<TNodeKey, TEdgeKey> _current;
    private GraphJourneyTickInterval _domain;
    private GraphJourneyTemporalCoverage _durationCoverage;
    private IGraphDurationContributionCursor? _durationCursor;
    private bool _durationReserved;
    private bool _durationStarted;
    private GraphJourneyTemporalCoverage _edgeCoverage;
    private IGraphJourneyAvailabilityCursor? _edgeCursor;
    private bool _edgeReserved;
    private GraphJourneyWindowEvidence _edgeWindow;
    private GraphDurationContribution _function;
    private bool _hasCurrent;
    private bool _nativeComplete;
    private GraphJourneyPriority _nativeMinimum;
    private GraphJourneyTemporalCoverage _nodeCoverage;
    private IGraphJourneyAvailabilityCursor? _nodeCursor;
    private bool _nodeReserved;
    private long? _pendingLast;
    private bool _piece;
    private bool _pieceCredit;
    private long _pieceLast;
    private long _position;
    private GraphJourneyTickInterval? _representable;
    private long _requiredEdgeProof;
    private GraphJourneyWindowEvidence _sourceWindow;
    private bool _started;
    private GraphJourneyTemporalCoverage _targetCoverage;
    private IGraphJourneyAvailabilityCursor? _targetCursor;
    private int _targetPosition;
    private bool _targetReserved;
    private long _targetSliceStart;
    private int _wideAnalyzedRows;
    private bool _wideCertified;
    private GraphJourneyBoundaryCandidate? _wideEnvelope;
    private GraphJourneyPriority? _wideLower;
    private GraphJourneyWideWork<TNodeKey, TEdgeKey>? _wideOutgoing;

    internal GraphJourneyDepartureCursor(
        GraphExecutionScope execution,
        GraphJourneyStateStore<TNodeKey, TEdgeKey> state,
        int parent,
        GraphJourneyPriority priority,
        in GraphJourneyEdgeFacts<TNodeKey, TEdgeKey> edge,
        GraphJourneyRequest request,
        GraphRules rules,
        IEqualityComparer<TNodeKey> comparer,
        GraphTraversalDirection direction,
        TNodeKey target,
        GraphJourneyRangeObligations boundaries,
        GraphJourneyDiagnostics? diagnostics,
        bool translation
    ) : base(execution, state, parent, priority, GraphRetainedRole.DepartureWork)
    {
        _edge = edge;
        _request = request;
        _rules = rules;
        _comparer = comparer;
        _direction = direction;
        _target = target;
        _boundaries = boundaries;
        _diagnostics = diagnostics;
        _translation = translation;
    }

    private long NodeProof => State.Borrow(Parent)
        .Node.Availability is null
        ? GraphTickRange.MaximumExclusive
        : _nodeCoverage.ProvenUntilExclusive;

    private long EdgeProof => _edge.Availability is null
        ? GraphTickRange.MaximumExclusive
        : _edgeCoverage.ProvenUntilExclusive;

    private long DurationProof => _durationCoverage.ProvenUntilExclusive;

    private long TargetProof => _targetCoverage.ProvenUntilExclusive;

    internal ref readonly GraphJourneyDepartureInterval<TNodeKey, TEdgeKey> Current => ref _current;

    /// <summary>Transfers the separately counted fixed-family owner to the agenda publisher exactly once.</summary>
    internal GraphJourneyWideWork<TNodeKey, TEdgeKey> TakeWide()
    {
        var work = _wideOutgoing ?? throw new InvalidOperationException("No wide-family handoff is pending.");
        _wideOutgoing = null;

        return work;
    }

    /// <summary>Transfers the already-paid attempt without giving later families another copy.</summary>
    internal Exception? ConsumeCurrent(
        Exception? primary
    )
    {
        if (_hasCurrent)
        {
            _hasCurrent = false;
            _current = default;
            Execution.Observations?.ChangeCapacity(GraphObservationStorage.SelectedIntervals, 1, 0);
            var failure = GraphReadCleanup.Release(Execution, 1, primary, GraphRetainedRole.SelectedInterval);
            NoteCleanupFailure(!ReferenceEquals(primary, failure));

            return failure;
        }

        return primary;
    }

    internal async ValueTask<GraphJourneyDepartureProgress> ReadAsync(
        CancellationToken cancellationToken
    )
    {
        if (_hasCurrent || _wideOutgoing is not null)
        {
            throw new InvalidOperationException("The previous departure handoff has not transferred ownership.");
        }

        Execution.Checkpoint(cancellationToken);

        if (!_started)
        {
            _started = true;
            var current = State.Borrow(Parent)
                .Node.Inspection.CanonicalKey;

            var arc = _edge.Arc;

            if (!GraphArcRules.Admit(_rules, _comparer, current, _direction, in arc, Execution))
            {
                return GraphJourneyDepartureProgress.Completed;
            }

            _attemptAvailable = true;

            var domain = GraphJourneyAdmission.DepartureDomain(in State.Borrow(Parent), _request, _translation);

            if (domain is not { } actual)
            {
                return GraphJourneyDepartureProgress.Completed;
            }

            _domain = actual;
            _position = actual.First;
            var nodeDemand = new GraphTickRange(
                State.Borrow(Parent)
                    .Arrival,
                actual.Last + 1);

            var departureDemand = new GraphTickRange(actual.First, actual.Last + 1);
            _nodeCoverage = new GraphJourneyTemporalCoverage(nodeDemand, nodeDemand.StartInclusive, false);
            _edgeCoverage = new GraphJourneyTemporalCoverage(departureDemand, actual.First, false);
            _durationCoverage = _edgeCoverage;
        }

        while (_position <= _domain.Last)
        {
            Execution.Checkpoint(cancellationToken);

            if (_piece)
            {
                if (ShouldReleaseWide())
                {
                    return ReleaseWide();
                }

                if (!_nativeComplete)
                {
                    var result = await ReadTargetAsync(cancellationToken)
                        .ConfigureAwait(false);

                    if (result is not GraphJourneyDepartureProgress.Completed)
                    {
                        return result;
                    }

                    _nativeComplete = true;
                    UpdatePiecePriority();

                    // WHY: The old family must become its own counted owner before these mutable fields advance.
                    if (_wideLower is not null)
                    {
                        ClearWindows(_targetWindows);

                        return ReleaseWide();
                    }
                }

                ClearWindows(_targetWindows);
                _position = _pieceLast + 1;
                _piece = false;
                UpdatePriority();
                RetireExpired();

                continue;
            }

            if (NodeProof <= _position)
            {
                await ReadNodeAsync(cancellationToken)
                    .ConfigureAwait(false);

                return GraphJourneyDepartureProgress.Pending;
            }

            if (EdgeProof <= _position)
            {
                await ReadEdgeAsync(cancellationToken)
                    .ConfigureAwait(false);

                return GraphJourneyDepartureProgress.Pending;
            }

            var safe = Math.Min(NodeProof, EdgeProof);
            var node = State.Borrow(Parent)
                .Node.Availability is null
                ? Unbounded()
                : Covering(
                    _nodeWindows,
                    State.Borrow(Parent)
                        .IsInitial
                        ? _position
                        : State.Borrow(Parent)
                            .Arrival,
                    new GraphTickRange(_nodeCoverage.Requested.StartInclusive, NodeProof));

            var edge = _edge.Availability is null
                ? Unbounded()
                : Covering(
                    _edgeWindows,
                    _position,
                    new GraphTickRange(_edgeCoverage.Requested.StartInclusive, EdgeProof));

            if (node is not { } source
                || !Contains(source.Known, _position)
                || edge is not { } available)
            {
                var next = safe;

                if (State.Borrow(Parent)
                        .IsInitial
                    && node is null)
                {
                    next = Math.Min(next, NextStart(_nodeWindows, _position, safe));
                }

                if (edge is null)
                {
                    next = Math.Min(next, NextStart(_edgeWindows, _position, safe));
                }

                _position = Math.Max(_position + 1, next);
                UpdatePriority();
                RetireExpired();

                continue;
            }

            if (!_durationStarted)
            {
                _durationStarted = true;
                _edge.ValidateDurationSelection();

                if (_edge.ConstantDuration is { } constant)
                {
                    AddDuration(
                        new GraphDurationContribution(
                            default,
                            GraphDurationArithmetic.RawConstant(constant),
                            BigInteger.Zero));

                    _durationCoverage = new GraphJourneyTemporalCoverage(
                        _durationCoverage.Requested,
                        _domain.Last + 1,
                        true,
                        true);
                }
                else if (_edge.DurationSource is null)
                {
                    throw new GraphDurationException(GraphDurationFailureReason.MissingDuration);
                }
            }

            if (DurationProof <= _position)
            {
                await ReadDurationAsync(cancellationToken)
                    .ConfigureAwait(false);

                return GraphJourneyDepartureProgress.Pending;
            }

            safe = Math.Min(safe, DurationProof);

            if (!PreparePiece(source, available, safe))
            {
                await ExtendEdgeProofAsync(cancellationToken)
                    .ConfigureAwait(false);
            }

            // WHY: A prepared piece and a later independent target-domain frame are separate bounded turns.
            return GraphJourneyDepartureProgress.Pending;
        }

        return GraphJourneyDepartureProgress.Completed;
    }

    private bool PreparePiece(
        GraphJourneyWindowEvidence source,
        GraphJourneyWindowEvidence available,
        long safe
    )
    {
        var last = Math.Min(
            Math.Min(_domain.Last, safe - 1),
            Math.Min(source.Known.EndExclusive, available.Known.EndExclusive) - 1);

        if (_pendingLast is { } fixedLast)
        {
            last = Math.Min(last, fixedLast);
        }

        GraphDurationContribution? selected = null;

        // WHY: Scan retained contributions in order to select the first active row and the next domain boundary.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var offset = 0; offset < _durations.Count; offset++)
        {
            Execution.Checkpoint();
            Execution.Observations?.RecordWork(GraphObservationMetric.PreparedSectionsScanned);
            var row = _durations[offset];
            last = NextBoundary(last, row.Domain.StartInclusive, _position);
            last = NextBoundary(last, row.Domain.EndExclusive, _position);

            if (row.Domain.Contains(_position))
            {
                selected ??= row;
            }
        }

        if (!_analysisCharged)
        {
            AcquireAnalysis();
            _analysisCharged = true;
        }

        if (selected is not { } function)
        {
            throw new GraphDurationException(GraphDurationFailureReason.MissingDuration);
        }

        // WHY: Check every active retained contribution against the selected function before accepting the slice.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var offset = 0; offset < _durations.Count; offset++)
        {
            Execution.Checkpoint();
            Execution.Observations?.RecordWork(GraphObservationMetric.PreparedSectionsScanned);
            var row = _durations[offset];

            if (row.Domain.Contains(_position))
            {
                Execution.Observations?.RecordWork(GraphObservationMetric.DurationAgreementChecks);

                if (!(last == _position
                    ? GraphDurationArithmetic.EqualAt(in function, in row, _position)
                    : GraphDurationArithmetic.Equivalent(in function, in row)))
                {
                    throw new GraphDurationException(GraphDurationFailureReason.ConflictingSections);
                }
            }
        }

        // WHY: Raw validity precedes inversion, which must not erase an invalid available start.
        var rawEndpoint = function.Function.ChangeTicks < 0
            ? last
            : _position;

        _ = GraphDurationArithmetic.EvaluateTicks(function.Function, rawEndpoint, function.OriginShift);
        var throughout = (_edge.AvailabilityRule ?? _request.EdgeAvailabilityRule)
            is GraphEdgeAvailabilityRule.Throughout;

        var firstArrival = _position
            + GraphDurationArithmetic.EvaluateTicks(
                function.Function,
                _position,
                function.OriginShift);

        var lastArrival = last + GraphDurationArithmetic.EvaluateTicks(function.Function, last, function.OriginShift);
        var maximumArrival = BigInteger.Max(firstArrival, lastArrival);

        if (_request.LatestArrivalUtc is { } deadline)
        {
            maximumArrival = BigInteger.Min(maximumArrival, deadline.Ticks);
        }

        var needed = (long)BigInteger.Min(
            GraphTickRange.MaximumExclusive,
            BigInteger.Max(_position + 1, maximumArrival));

        var knownEnd = available.Known.EndExclusive;
        var closedEnd = _edge.Availability is null
            ? null
            : available.Domain.EndExclusive;

        var nativeGapProved = knownEnd < EdgeProof;
        var gapProved = nativeGapProved
            || (_edgeCoverage.HasCompleteGlobalTailProof && closedEnd is { } finiteEnd && finiteEnd <= EdgeProof);

        if (throughout
            && needed > EdgeProof
            && !gapProved)
        {
            // WHY: Keep this family's upper bound fixed while extending its actual occupancy proof.
            // Enlarging the family with each new prefix would continually chase the same positive duration.
            _pendingLast ??= last;
            _requiredEdgeProof = needed;

            return false;
        }

        _function = function;
        _sourceWindow = source;
        _edgeWindow = available;
        _pieceLast = last;
        var piece = new GraphJourneyTickInterval(_position, last);

        var trueExclusion = BoundaryThrough(throughout, available);
        var family = BoundaryFamily(trueExclusion);
        var minimum = GraphJourneyBoundaryAnalysis.Minimum(
            in State.Borrow(Parent),
            _request,
            in family,
            observations: Execution.Observations);

        _wideLower = null;
        _wideEnvelope = null;
        _wideAnalyzedRows = 0;
        _wideCertified = false;

        if (minimum is { } possible
            && _edge.Target.Availability is { IsUnbounded: false })
        {
            _wideLower = possible.Priority;
        }
        else
        {
            PublishBoundary(minimum);
        }

        _representable = GraphJourneyTickIntervals.Solve(
            piece,
            in function,
            maximumArrival: _request.LatestArrivalUtc?.Ticks is { } maximum
                ? Math.Min(maximum, DateTime.MaxValue.Ticks)
                : DateTime.MaxValue.Ticks,
            throughEnd: throughout
                ? knownEnd
                : null,
            maximumDuration: long.MaxValue,
            observations: Execution.Observations);

        _nativeComplete = _representable is null;

        if (_representable is { } native)
        {
            _nativeMinimum = GraphJourneyBoundaryAnalysis.MinimumPriority(
                in State.Borrow(Parent),
                _request,
                native,
                in function,
                Execution.Observations);
        }

        _piece = true;
        _pendingLast = null;
        _analysisCharged = false;
        _pieceCredit = true;
        _targetPosition = 0;

        var complete = _edge.Target.Availability is null;
        var targetDemand = new GraphTickRange(0, GraphTickRange.MaximumExclusive);
        _targetCoverage = new GraphJourneyTemporalCoverage(
            targetDemand,
            complete
                ? GraphTickRange.MaximumExclusive
                : 0,
            complete,
            complete);

        _targetSliceStart = 0;

        if (_representable is not null
            && _edge.Target.Availability is null)
        {
            AddWindow(_targetWindows, default);
        }

        UpdatePiecePriority();

        return true;
    }

    private void AcquireAnalysis()
    {
        if (_attemptAvailable)
        {
            _attemptAvailable = false;
        }
        else
        {
            Execution.AcquireTransition();
        }
    }

    private async ValueTask<GraphJourneyDepartureProgress> ReadTargetAsync(
        CancellationToken cancellationToken
    )
    {
        if (_representable is not { } representable)
        {
            return GraphJourneyDepartureProgress.Completed;
        }

        if (_targetSliceStart < TargetProof
            && _targetPosition < _targetWindows.Count)
        {
            AcquireTargetAnalysis();
            var index = _targetPosition++;
            var window = _targetWindows[index];
            AnalyzeWideEnvelope(index, window);
            var first = BigInteger.Max(_targetSliceStart, window.StartInclusive ?? _targetSliceStart);
            var end = BigInteger.Min(TargetProof, window.EndExclusive ?? TargetProof);

            if (first >= end)
            {
                CompleteOrdinaryCertificate();
                UpdatePiecePriority();

                return GraphJourneyDepartureProgress.Pending;
            }

            // WHY: The inversion consumes only a handed-off native slice. The raw true domain is
            // preserved separately and cannot authorize occupancy or R2 outside its coverage proof.
            var admitted = GraphJourneyTickIntervals.Solve(
                representable,
                in _function,
                new GraphJourneyTemporalRange(first, end),
                observations: Execution.Observations);

            if (admitted is not { } range)
            {
                CompleteOrdinaryCertificate();
                UpdatePiecePriority();

                return GraphJourneyDepartureProgress.Pending;
            }

            var arrival = (long)Arrival(range.First);
            var evidence = Covering(
                    _targetWindows,
                    arrival,
                    new GraphTickRange(_targetCoverage.Requested.StartInclusive, TargetProof))
                ?? throw new InvalidOperationException("A target family has no handed-off availability proof.");

            Execution.Retain(1, GraphRetainedRole.SelectedInterval);
            Execution.Observations?.ChangeCapacity(GraphObservationStorage.SelectedIntervals, 0, 1);
            _current = new GraphJourneyDepartureInterval<TNodeKey, TEdgeKey>(
                range,
                _edge,
                _function,
                _sourceWindow,
                _edgeWindow,
                evidence);

            _hasCurrent = true;
            CompleteOrdinaryCertificate();
            UpdatePiecePriority();

            return GraphJourneyDepartureProgress.Interval;
        }

        _targetSliceStart = Math.Max(_targetSliceStart, TargetProof);

        if (_targetCoverage.IsComplete)
        {
            GraphReadCleanup.Throw(
                await CloseTargetAsync(null)
                    .ConfigureAwait(false));

            CompleteOrdinaryCertificate();

            return GraphJourneyDepartureProgress.Completed;
        }

        if (_targetCursor is null)
        {
            var first = Arrival(representable.First);
            var last = Arrival(representable.Last);
            var imageFirst = (long)BigInteger.Min(first, last);
            var bridgeFirst = State.ContinuityStart(_edge.Target.Inspection.CanonicalKey, imageFirst);
            var demand = new GraphTickRange(bridgeFirst, (long)BigInteger.Max(first, last) + 1);
            _targetCoverage = new GraphJourneyTemporalCoverage(demand, bridgeFirst, false);
            _targetSliceStart = imageFirst;
            Execution.Retain(1, GraphRetainedRole.SourceCursor);
            _targetReserved = true;

            if (_diagnostics is not null)
            {
                _diagnostics.TemporalOpens++;
            }

            Execution.Observations?.RecordWork(GraphObservationMetric.AvailabilitySourceOpens);
            _targetCursor = await _edge.Target.Availability!
                .OpenAsync(
                    _targetCoverage.Requested,
                    Execution,
                    cancellationToken)
                .ConfigureAwait(false);

            RecordCoverage(_targetCursor.Coverage, ref _targetCoverage, false);
        }

        Execution.Observations?.RecordWork(GraphObservationMetric.AvailabilitySourceReads);
        var batch = await _targetCursor
            .ReadAsync(BatchSize, cancellationToken)
            .ConfigureAwait(false);

        Execution.Observations?.RecordWork(
            batch is null
                ? GraphObservationMetric.AvailabilitySourceEofs
                : GraphObservationMetric.AvailabilityRowsReturned,
            batch?.Count ?? 1);

        if (_diagnostics is not null)
        {
            _diagnostics.SourceReads++;
        }

        Exception? failure = null;

        try
        {
            if (batch is not null)
            {
                for (var index = 0; index < batch.Count; index++)
                {
                    Execution.Checkpoint(cancellationToken);
                    AddWindow(_targetWindows, batch[index]);
                }
            }

            RecordCoverage(_targetCursor.Coverage, ref _targetCoverage, batch is null);
            _targetPosition = 0;
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        RetireBatch(batch, failure);

        if (_targetCoverage.IsComplete)
        {
            // WHY: A complete source certificate is usable for negative qualification only after cleanup succeeds.
            GraphReadCleanup.Throw(
                await CloseTargetAsync(null)
                    .ConfigureAwait(false));

            CompleteOrdinaryCertificate();
        }

        UpdatePiecePriority();

        return GraphJourneyDepartureProgress.Pending;
    }

    private BigInteger Arrival(
        long departure
    )
        => departure + GraphDurationArithmetic.EvaluateTicks(_function.Function, departure, _function.OriginShift);

    /// <summary>Consumes a piece's fused target credit once across ordinary and tail-domain analyses.</summary>
    private void AcquireTargetAnalysis()
    {
        if (_pieceCredit)
        {
            _pieceCredit = false;
        }
        else
        {
            Execution.AcquireTransition();
        }
    }

    private BigInteger? BoundaryThrough(
        bool throughout,
        GraphJourneyWindowEvidence available
    )
    {
        // WHY: A finite terminal upper bound can exclude wide arrivals, but never authorize occupancy
        // outside Known. A native proved gap needs no inference about the undisclosed global tail.
        return (throughout, available.Known.EndExclusive < EdgeProof, _edgeCoverage.HasCompleteGlobalTailProof) switch
        {
            (true, true, _) => available.Known.EndExclusive,
            (true, false, true) => available.Domain.EndExclusive,
            _ => null,
        };
    }

    private GraphJourneyBoundaryFamily BoundaryFamily(
        BigInteger? through
    ) => new(
        new GraphJourneyTickInterval(_position, _pieceLast),
        _function,
        through,
        !_comparer.Equals(_edge.Arc.Neighbor, _target));

    private GraphJourneyBoundaryFamily BoundaryFamily()
    {
        var throughout = (_edge.AvailabilityRule ?? _request.EdgeAvailabilityRule)
            is GraphEdgeAvailabilityRule.Throughout;

        return BoundaryFamily(BoundaryThrough(throughout, _edgeWindow));
    }

    private GraphJourneyPriority? FutureMinimum()
        => _pieceLast < _domain.Last
            ? LowerAt(_pieceLast + 1, _pieceLast + 1)
            : null;

    private bool ShouldReleaseWide()
    {
        if (_wideLower is not { } wide)
        {
            return false;
        }

        if (_nativeComplete)
        {
            return true;
        }

        if (_targetCoverage.HasCompleteGlobalTailProof
            && _targetCursor is null
            && !_targetReserved
            && _wideAnalyzedRows < _targetWindows.Count)
        {
            // WHY: Already-delivered complete ordinary proof is analyzed one frame per turn;
            // reopening a dedicated tail would duplicate IO and lose the available fused frame.
            return false;
        }

        if (_request.Objective is GraphJourneyObjective.Any or GraphJourneyObjective.Existence)
        {
            return false;
        }

        var future = FutureMinimum();
        var native = RemainingNativeMinimum();

        return (native is null || wide.CompareTo(native.Value) < 0)
            && (future is null || wide.CompareTo(future.Value) < 0);
    }

    private GraphJourneyDepartureProgress ReleaseWide()
    {
        if (_wideLower is not { } priority)
        {
            throw new InvalidOperationException("The fixed wide family is missing.");
        }

        if (_wideCertified)
        {
            PublishBoundary(_wideEnvelope);
            _wideLower = null;
            UpdatePiecePriority();

            return GraphJourneyDepartureProgress.Pending;
        }

        var family = BoundaryFamily();
        var credit = _pieceCredit;
        _pieceCredit = false;
        _wideOutgoing = new GraphJourneyWideWork<TNodeKey, TEdgeKey>(
            Execution,
            State,
            Parent,
            priority,
            in family,
            _request,
            _edge.Target.Availability!,
            _boundaries,
            _diagnostics,
            credit);

        _wideLower = null;
        UpdatePiecePriority();

        return GraphJourneyDepartureProgress.Wide;
    }

    private void AnalyzeWideEnvelope(
        int index,
        GraphJourneyTemporalRange domain
    )
    {
        if (_wideLower is null
            || index < _wideAnalyzedRows)
        {
            return;
        }

        var family = BoundaryFamily();
        _wideEnvelope = GraphJourneyBoundaryAnalysis.Least(
            _wideEnvelope,
            GraphJourneyBoundaryAnalysis.Minimum(
                in State.Borrow(Parent),
                _request,
                in family,
                domain,
                Execution.Observations));

        _wideAnalyzedRows = index + 1;
    }

    private void CompleteOrdinaryCertificate()
    {
        if (_wideLower is null
            || _wideAnalyzedRows != _targetWindows.Count
            || !_targetCoverage.HasCompleteGlobalTailProof
            || _targetCursor is not null
            || _targetReserved)
        {
            return;
        }

        // WHY: The certificate covers every undisclosed future at/after its real requested end E.
        // E need not be K. This only excludes wide candidates; positive admission still uses Known.
        _wideCertified = true;
        _wideLower = _wideEnvelope?.Priority;
    }

    private void PublishBoundary(
        GraphJourneyBoundaryCandidate? minimum
    )
    {
        if (minimum is { } boundary)
        {
            _boundaries.Add(boundary.Priority, boundary.Duration);
        }
    }

    private long NextHops()
    {
        var hops = State.Borrow(Parent)
            .Hops;

        return hops == long.MaxValue
            ? throw new GraphJourneyException(GraphJourneyFailureReason.WitnessNotRepresentable)
            : hops + 1;
    }

    private void UpdatePriority()
        => Priority = LowerAt(_position, _position);

    private GraphJourneyPriority LowerAt(
        long departure,
        BigInteger arrival
    )
    {
        ref readonly var parent = ref State.Borrow(Parent);
        var lower = BigInteger.Max(departure, arrival);
        BigInteger primary;

        if (_request.Objective is not GraphJourneyObjective.Fastest)
        {
            primary = lower;
        }
        else if (parent.IsInitial
            && _request.StartMode is GraphJourneyStartMode.AtOrAfter
            && !_translation)
        {
            // WHY: A declared constant bounds every unread departure; a sampled profile does not.
            primary = _durationStarted && _edge.ConstantDuration is { Ticks: >= 0 } constant
                ? constant.Ticks
                : 0;
        }
        else
        {
            primary = BigInteger.Max(0, lower - parent.FirstDeparture);
        }

        return new GraphJourneyPriority(primary, NextHops());
    }

    /// <summary>Refines only remaining native work from delivered metadata without another domain inverse.</summary>
    private GraphJourneyPriority? RemainingNativeMinimum()
    {
        if (_nativeComplete || _representable is null)
        {
            return null;
        }

        BigInteger? next = _targetCoverage.IsComplete
            ? null
            : TargetProof;

        // WHY: Rows need not be ordered. A paid interval must compete with every remaining native
        // slice and the unread prefix, rather than the already-consumed whole-piece minimum alone.
        // This metadata scan performs no independently charged Solve/Evaluate or extra stored-row copy.
        for (var index = _targetPosition; index < _targetWindows.Count; index++)
        {
            Execution.Checkpoint();
            Execution.Observations?.RecordWork(GraphObservationMetric.AvailabilityWindowsScanned);
            var row = _targetWindows[index];
            var start = BigInteger.Max(_targetSliceStart, row.StartInclusive ?? _targetSliceStart);
            var end = BigInteger.Min(TargetProof, row.EndExclusive ?? TargetProof);

            if (start < end)
            {
                next = next is { } previous
                    ? BigInteger.Min(previous, start)
                    : start;
            }
        }

        if (next is not { } arrival)
        {
            return null;
        }

        var metadata = LowerAt(_position, arrival);

        return metadata.CompareTo(_nativeMinimum) > 0
            ? metadata
            : _nativeMinimum;
    }

    private void UpdatePiecePriority()
    {
        var minimum = FutureMinimum();

        if (RemainingNativeMinimum() is { } native)
        {
            minimum = minimum is { } previous && previous.CompareTo(native) <= 0
                ? previous
                : native;
        }

        if (_wideLower is { } wide)
        {
            minimum = minimum is { } previous && previous.CompareTo(wide) <= 0
                ? previous
                : wide;
        }

        Priority = minimum ?? LowerAt(_pieceLast + 1, _pieceLast + 1);
    }

    private async ValueTask ReadNodeAsync(
        CancellationToken cancellationToken
    )
    {
        if (_nodeCursor is null)
        {
            Execution.Retain(1, GraphRetainedRole.SourceCursor);
            _nodeReserved = true;

            if (_diagnostics is not null)
            {
                _diagnostics.TemporalOpens++;
            }

            Execution.Observations?.RecordWork(GraphObservationMetric.AvailabilitySourceOpens);
            _nodeCursor = await State.Borrow(Parent)
                .Node.Availability!
                .OpenAsync(
                    _nodeCoverage.Requested,
                    Execution,
                    cancellationToken)
                .ConfigureAwait(false);

            RecordCoverage(_nodeCursor.Coverage, ref _nodeCoverage, false);
        }

        Execution.Observations?.RecordWork(GraphObservationMetric.AvailabilitySourceReads);
        var batch = await _nodeCursor
            .ReadAsync(BatchSize, cancellationToken)
            .ConfigureAwait(false);

        CopyWindows(batch, _nodeWindows);
        RecordCoverage(_nodeCursor.Coverage, ref _nodeCoverage, batch is null);
    }

    private async ValueTask ReadEdgeAsync(
        CancellationToken cancellationToken
    )
    {
        if (_edgeCursor is null)
        {
            Execution.Retain(1, GraphRetainedRole.SourceCursor);
            _edgeReserved = true;

            if (_diagnostics is not null)
            {
                _diagnostics.TemporalOpens++;
            }

            Execution.Observations?.RecordWork(GraphObservationMetric.AvailabilitySourceOpens);
            _edgeCursor = await _edge.Availability!
                .OpenAsync(
                    _edgeCoverage.Requested,
                    Execution,
                    cancellationToken)
                .ConfigureAwait(false);

            RecordCoverage(_edgeCursor.Coverage, ref _edgeCoverage, false);
        }

        Execution.Observations?.RecordWork(GraphObservationMetric.AvailabilitySourceReads);
        var batch = await _edgeCursor
            .ReadAsync(BatchSize, cancellationToken)
            .ConfigureAwait(false);

        CopyWindows(batch, _edgeWindows);
        RecordCoverage(_edgeCursor.Coverage, ref _edgeCoverage, batch is null);
    }

    private async ValueTask ReadDurationAsync(
        CancellationToken cancellationToken
    )
    {
        if (_durationCursor is null)
        {
            Execution.Retain(1, GraphRetainedRole.SourceCursor);
            _durationReserved = true;

            if (_diagnostics is not null)
            {
                _diagnostics.TemporalOpens++;
            }

            Execution.Observations?.RecordWork(GraphObservationMetric.DurationSourceOpens);
            _durationCursor = await _edge.DurationSource!
                .OpenAsync(
                    new GraphTickRange(_domain.First, _domain.Last + 1),
                    Execution,
                    cancellationToken)
                .ConfigureAwait(false);

            RecordCoverage(_durationCursor.Coverage, ref _durationCoverage, false);
        }

        Execution.Observations?.RecordWork(GraphObservationMetric.DurationSourceReads);
        var batch = await _durationCursor
            .ReadAsync(BatchSize, cancellationToken)
            .ConfigureAwait(false);

        Execution.Observations?.RecordWork(
            batch is null
                ? GraphObservationMetric.DurationSourceEofs
                : GraphObservationMetric.DurationRowsReturned,
            batch?.Count ?? 1);

        if (_diagnostics is not null)
        {
            _diagnostics.SourceReads++;
        }

        Exception? failure = null;

        try
        {
            if (batch is not null)
            {
                for (var index = 0; index < batch.Count; index++)
                {
                    Execution.Checkpoint(cancellationToken);
                    AddDuration(batch[index]);
                }
            }

            RecordCoverage(_durationCursor.Coverage, ref _durationCoverage, batch is null);
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        RetireBatch(batch, failure);
    }

    /// <summary>Publishes only observations accepted by the shared coverage-progress authority.</summary>
    private static void RecordCoverage(
        GraphJourneyTemporalCoverage current,
        ref GraphJourneyTemporalCoverage previous,
        bool endOfDemand
    )
    {
        current.ValidateProgress(previous.Requested, previous, endOfDemand);
        previous = current;
    }

    private async ValueTask ExtendEdgeProofAsync(
        CancellationToken cancellationToken
    )
    {
        if (_requiredEdgeProof > _edgeCoverage.Requested.EndExclusive)
        {
            if (_edgeCursor is not null)
            {
                Execution.Observations?.RecordWork(GraphObservationMetric.CursorCleanups);
            }

            var failure = await GraphReadCleanup
                .CaptureAsync(_edgeCursor, null)
                .ConfigureAwait(false);

            _edgeCursor = null;

            if (_edgeReserved)
            {
                _edgeReserved = false;
                failure = GraphReadCleanup.Release(Execution, 1, failure, GraphRetainedRole.SourceCursor);
            }

            NoteCleanupFailure(failure is not null);
            GraphReadCleanup.Throw(failure);
            ClearWindows(_edgeWindows);

            var demand = new GraphTickRange(_domain.First, _requiredEdgeProof);
            _edgeCoverage = new GraphJourneyTemporalCoverage(demand, demand.StartInclusive, false);
        }

        await ReadEdgeAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    private void CopyWindows(
        GraphJourneyWindowBatch? batch,
        List<GraphJourneyTemporalRange> destination
    )
    {
        if (_diagnostics is not null)
        {
            _diagnostics.SourceReads++;
        }

        Execution.Observations?.RecordWork(
            batch is null
                ? GraphObservationMetric.AvailabilitySourceEofs
                : GraphObservationMetric.AvailabilityRowsReturned,
            batch?.Count ?? 1);

        Exception? failure = null;

        try
        {
            if (batch is not null)
            {
                for (var index = 0; index < batch.Count; index++)
                {
                    Execution.Checkpoint();
                    AddWindow(destination, batch[index]);
                }
            }
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        RetireBatch(batch, failure);
    }

    private void RetireBatch(
        IDisposable? batch,
        Exception? primary
    )
    {
        var failure = GraphReadCleanup.Capture(batch, primary);
        NoteCleanupFailure(!ReferenceEquals(primary, failure));
        GraphReadCleanup.Throw(failure);
    }

    private void AddWindow(
        List<GraphJourneyTemporalRange> windows,
        GraphJourneyTemporalRange value
    )
    {
        Execution.Retain(1, GraphRetainedRole.AvailabilityWorkingRow);

        var capacity = windows.Capacity;

        try
        {
            windows.Add(value);
            Execution.Observations?.RecordWork(GraphObservationMetric.AvailabilityRowsCopied);
        }
        catch (Exception primary)
        {
            GraphReadCleanup.Throw(
                GraphReadCleanup.Release(
                    Execution,
                    1,
                    primary,
                    GraphRetainedRole.AvailabilityWorkingRow));

            throw;
        }
        finally
        {
            Execution.Observations?.ChangeCapacity(
                GraphObservationStorage.AvailabilityRows,
                capacity,
                windows.Capacity);
        }
    }

    private void AddDuration(
        GraphDurationContribution value
    )
    {
        Execution.Retain(1, GraphRetainedRole.DurationWorkingRow);

        var capacity = _durations.Capacity;

        try
        {
            _durations.Add(value);
            Execution.Observations?.ObserveMagnitude(GraphObservationNumeric.DurationOrigin, value.OriginShift);
            Execution.Observations?.RecordWork(GraphObservationMetric.DurationRowsCopied);
        }
        catch (Exception primary)
        {
            GraphReadCleanup.Throw(
                GraphReadCleanup.Release(
                    Execution,
                    1,
                    primary,
                    GraphRetainedRole.DurationWorkingRow));

            throw;
        }
        finally
        {
            Execution.Observations?.ChangeCapacity(GraphObservationStorage.DurationRows, capacity, _durations.Capacity);
        }
    }

    private GraphJourneyWindowEvidence? Covering(
        List<GraphJourneyTemporalRange> windows,
        long instant,
        GraphTickRange proof
    )
    {
        if (!Contains(proof, instant))
        {
            return null;
        }

        GraphJourneyTemporalRange? union = null;
        var changed = true;

        while (changed)
        {
            changed = false;

            // WHY: Revisit the retained rows until no overlap extends the connected availability component.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < windows.Count; index++)
            {
                Execution.Checkpoint();
                Execution.Observations?.RecordWork(GraphObservationMetric.AvailabilityWindowsScanned);
                var row = windows[index];

                if (union is not { } current)
                {
                    if (row.Contains(instant))
                    {
                        union = row;
                        changed = true;
                    }

                    continue;
                }

                if ((current.EndExclusive is { } end && row.StartInclusive is { } start && start > end)
                    || (row.EndExclusive is { } otherEnd
                        && current.StartInclusive is { } otherStart
                        && otherStart > otherEnd))
                {
                    continue;
                }

                BigInteger? lower = current.StartInclusive is { } a && row.StartInclusive is { } b
                    ? BigInteger.Min(a, b)
                    : null;

                BigInteger? upper = current.EndExclusive is { } c && row.EndExclusive is { } d
                    ? BigInteger.Max(c, d)
                    : null;

                var combined = new GraphJourneyTemporalRange(lower, upper);
                changed |= combined != current;
                union = combined;
            }
        }

        if (union is not { } domain)
        {
            return null;
        }

        var first = BigInteger.Max(proof.StartInclusive, domain.StartInclusive ?? proof.StartInclusive);
        var last = BigInteger.Min(proof.EndExclusive, domain.EndExclusive ?? proof.EndExclusive);

        return new GraphJourneyWindowEvidence(domain, new GraphTickRange((long)first, (long)last));
    }

    private static GraphJourneyWindowEvidence Unbounded()
        => new(default, new GraphTickRange(0, GraphTickRange.MaximumExclusive));

    private static bool Contains(
        GraphTickRange range,
        long instant
    )
        => instant >= range.StartInclusive && instant < range.EndExclusive;

    private long NextStart(
        List<GraphJourneyTemporalRange> windows,
        long instant,
        long fallback
    )
    {
        // WHY: Compare all retained starts to find the next boundary without assuming source row order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < windows.Count; index++)
        {
            Execution.Checkpoint();
            Execution.Observations?.RecordWork(GraphObservationMetric.AvailabilityWindowsScanned);

            if (windows[index].StartInclusive is { } start
                && start > instant
                && start < fallback)
            {
                fallback = (long)start;
            }
        }

        return fallback;
    }

    private static long NextBoundary(
        long last,
        BigInteger? bound,
        long first
    ) => bound is { } finite && finite > first && finite - 1 < last
        ? (long)(finite - 1)
        : last;

    private void RetireExpired()
    {
        // WHY: Removing from the end leaves every unvisited window at its original index.
        for (var index = _edgeWindows.Count - 1; index >= 0; index--)
        {
            Execution.Checkpoint();
            Execution.Observations?.RecordWork(GraphObservationMetric.AvailabilityWindowsScanned);

            if (_edgeWindows[index].EndExclusive is { } end
                && end <= _position)
            {
                _edgeWindows.RemoveAt(index);
                Execution.Release(1, GraphRetainedRole.AvailabilityWorkingRow);
                Execution.Observations?.RecordWork(GraphObservationMetric.AvailabilityPrefixDrops);
            }
        }

        // WHY: Removing from the end leaves every unvisited duration at its original index.
        for (var index = _durations.Count - 1; index >= 0; index--)
        {
            Execution.Checkpoint();
            Execution.Observations?.RecordWork(GraphObservationMetric.PreparedSectionsScanned);

            if (_durations[index].Domain.EndExclusive is { } end
                && end <= _position)
            {
                _durations.RemoveAt(index);
                Execution.Release(1, GraphRetainedRole.DurationWorkingRow);
                Execution.Observations?.RecordWork(GraphObservationMetric.DurationPrefixDrops);
            }
        }

        if (State.Borrow(Parent)
            .IsInitial)
        {
            // WHY: Removing from the end leaves every unvisited node window at its original index.
            for (var index = _nodeWindows.Count - 1; index >= 0; index--)
            {
                Execution.Checkpoint();
                Execution.Observations?.RecordWork(GraphObservationMetric.AvailabilityWindowsScanned);

                if (_nodeWindows[index].EndExclusive is { } end
                    && end <= _position)
                {
                    _nodeWindows.RemoveAt(index);
                    Execution.Release(1, GraphRetainedRole.AvailabilityWorkingRow);
                    Execution.Observations?.RecordWork(GraphObservationMetric.AvailabilityPrefixDrops);
                }
            }
        }
    }

    private void ClearWindows(
        List<GraphJourneyTemporalRange> windows
    )
    {
        var count = windows.Count;
        windows.Clear();
        Execution.Release(count, GraphRetainedRole.AvailabilityWorkingRow);
    }

    private async ValueTask<Exception?> CloseTargetAsync(
        Exception? failure
    )
    {
        var original = failure;

        if (_targetCursor is not null)
        {
            Execution.Observations?.RecordWork(GraphObservationMetric.CursorCleanups);
        }

        failure = await GraphReadCleanup
            .CaptureAsync(_targetCursor, failure)
            .ConfigureAwait(false);

        _targetCursor = null;

        if (_targetReserved)
        {
            _targetReserved = false;
            failure = GraphReadCleanup.Release(Execution, 1, failure, GraphRetainedRole.SourceCursor);
        }

        NoteCleanupFailure(!ReferenceEquals(original, failure));

        return failure;
    }

    protected override async ValueTask<Exception?> CloseAsync(
        Exception? primary
    )
    {
        primary = await GraphReadCleanup
            .CaptureAsync(_wideOutgoing, primary)
            .ConfigureAwait(false);

        _wideOutgoing = null;
        primary = await CloseTargetAsync(primary)
            .ConfigureAwait(false);

        if (_nodeCursor is not null)
        {
            Execution.Observations?.RecordWork(GraphObservationMetric.CursorCleanups);
        }

        primary = await GraphReadCleanup
            .CaptureAsync(_nodeCursor, primary)
            .ConfigureAwait(false);

        if (_edgeCursor is not null)
        {
            Execution.Observations?.RecordWork(GraphObservationMetric.CursorCleanups);
        }

        primary = await GraphReadCleanup
            .CaptureAsync(_edgeCursor, primary)
            .ConfigureAwait(false);

        if (_durationCursor is not null)
        {
            Execution.Observations?.RecordWork(GraphObservationMetric.CursorCleanups);
        }

        primary = await GraphReadCleanup
            .CaptureAsync(_durationCursor, primary)
            .ConfigureAwait(false);

        var windows = _nodeWindows.Count + (long)_edgeWindows.Count + _targetWindows.Count;
        var durations = _durations.Count;
        var cursors = (_nodeReserved
                ? 1
                : 0)
            + (_edgeReserved
                ? 1
                : 0)
            + (_durationReserved
                ? 1
                : 0);

        var selected = _hasCurrent
            ? 1
            : 0;

        Execution.Observations?.ChangeCapacity(GraphObservationStorage.AvailabilityRows, _nodeWindows.Capacity, 0);
        Execution.Observations?.ChangeCapacity(GraphObservationStorage.AvailabilityRows, _edgeWindows.Capacity, 0);
        Execution.Observations?.ChangeCapacity(GraphObservationStorage.AvailabilityRows, _targetWindows.Capacity, 0);
        Execution.Observations?.ChangeCapacity(GraphObservationStorage.DurationRows, _durations.Capacity, 0);
        Execution.Observations?.ChangeCapacity(GraphObservationStorage.SelectedIntervals, selected, 0);
        _nodeWindows.Clear();
        _edgeWindows.Clear();
        _targetWindows.Clear();
        _durations.Clear();

        // WHY: This is the same single actual release, with its existing heterogeneous owners decomposed atomically.
        return GraphReadCleanup.ReleaseMany(
            Execution,
            [
                new GraphRetainedRelease(windows, GraphRetainedRole.AvailabilityWorkingRow),
                new GraphRetainedRelease(durations, GraphRetainedRole.DurationWorkingRow),
                new GraphRetainedRelease(cursors, GraphRetainedRole.SourceCursor),
                new GraphRetainedRelease(selected, GraphRetainedRole.SelectedInterval),
            ],
            primary);
    }
}
