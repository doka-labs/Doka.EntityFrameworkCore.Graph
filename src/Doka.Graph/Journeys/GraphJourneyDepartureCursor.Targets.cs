namespace Doka.Graph;

internal sealed partial class GraphJourneyDepartureCursor<TNodeKey, TEdgeKey>
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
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
            return AnalyzeTargetWindow(representable);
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

    /// <summary>Inverts one proved target window and transfers one counted departure interval.</summary>
    private GraphJourneyDepartureProgress AnalyzeTargetWindow(
        GraphJourneyTickInterval representable
    )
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
}
