namespace Doka.Graph;

internal sealed partial class GraphJourneyDepartureCursor<TNodeKey, TEdgeKey>
{
    /// <summary>Admits the edge and initializes its finite departure and source-coverage domains.</summary>
    private bool InitializeDepartureDomain()
    {
        _started = true;
        var current = State.Borrow(Parent)
            .Node.Inspection.CanonicalKey;

        var arc = _edge.Arc;

        if (!GraphArcRules.Admit(_rules, _comparer, current, _direction, in arc, Execution))
        {
            return false;
        }

        _attemptAvailable = true;

        var domain = GraphJourneyAdmission.DepartureDomain(in State.Borrow(Parent), _request, _translation);

        if (domain is not { } actual)
        {
            return false;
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

        return true;
    }

    /// <summary>Initializes exactly one constant or mapped duration source for the admitted edge.</summary>
    private void EnsureDurationSelection()
    {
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

    private BigInteger Arrival(
        long departure
    ) => departure + GraphDurationArithmetic.EvaluateTicks(_function.Function, departure, _function.OriginShift);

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

    private long NextHops()
    {
        var hops = State.Borrow(Parent)
            .Hops;

        return hops == long.MaxValue
            ? throw new GraphJourneyException(GraphJourneyFailureReason.WitnessNotRepresentable)
            : hops + 1;
    }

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
}
