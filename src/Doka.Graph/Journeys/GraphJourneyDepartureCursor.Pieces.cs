namespace Doka.Graph;

internal sealed partial class GraphJourneyDepartureCursor<TNodeKey, TEdgeKey>
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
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

        var function = SelectDuration(ref last);

        var throughout = (_edge.AvailabilityRule ?? _request.EdgeAvailabilityRule)
            is GraphEdgeAvailabilityRule.Throughout;

        if (!ProvePieceOccupancy(in function, available, last, throughout))
        {
            return false;
        }

        var knownEnd = available.Known.EndExclusive;
        _function = function;
        _sourceWindow = source;
        _edgeWindow = available;
        _pieceLast = last;
        var piece = new GraphJourneyTickInterval(_position, last);

        PrepareBoundary(throughout, available);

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

        StartPiece();
        UpdatePiecePriority();

        return true;
    }

    /// <summary>Publishes the piece's lower boundary or defers it to the wide target envelope.</summary>
    private void PrepareBoundary(
        bool throughout,
        GraphJourneyWindowEvidence available
    )
    {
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
    }

    /// <summary>Resets the per-piece analysis state and the target coverage before its first slice.</summary>
    private void StartPiece()
    {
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
    }

    /// <summary>Selects one active duration and proves agreement across the complete retained slice.</summary>
    private GraphDurationContribution SelectDuration(
        ref long last
    )
    {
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

        var function = selected
            ?? throw new GraphDurationException(GraphDurationFailureReason.MissingDuration);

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

        return function;
    }

    /// <summary>Extends occupancy proof before a positive-duration slice can be installed.</summary>
    private bool ProvePieceOccupancy(
        in GraphDurationContribution function,
        GraphJourneyWindowEvidence available,
        long last,
        bool throughout
    )
    {
        // WHY: Raw validity precedes inversion, which must not erase an invalid available start.
        var rawEndpoint = function.Function.ChangeTicks < 0
            ? last
            : _position;

        _ = GraphDurationArithmetic.EvaluateTicks(function.Function, rawEndpoint, function.OriginShift);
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

        return true;
    }
}
