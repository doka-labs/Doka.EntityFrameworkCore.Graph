namespace Doka.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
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
            BeginTargetRead(representable);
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

        RetireBatch(batch, AcceptTargets(batch, _targetCursor, cancellationToken));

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

    /// <summary>Opens the arrival demand of the representable departure range and reserves its cursor.</summary>
    private void BeginTargetRead(
        GraphJourneyTickInterval representable
    )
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
    }

    /// <summary>
    /// Records one target read and appends its windows; returns the failure to retire with the batch.
    /// </summary>
    private Exception? AcceptTargets(
        GraphJourneyWindowBatch? batch,
        IGraphJourneyAvailabilityCursor cursor,
        CancellationToken cancellationToken
    )
    {
        Execution.Observations?.RecordWork(
            batch is null
                ? GraphObservationMetric.AvailabilitySourceEofs
                : GraphObservationMetric.AvailabilityRowsReturned,
            batch?.Count ?? 1);

        if (_diagnostics is not null)
        {
            _diagnostics.SourceReads++;
        }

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

            RecordCoverage(cursor.Coverage, ref _targetCoverage, batch is null);
            _targetPosition = 0;

            return null;
        }
        catch (Exception primary)
        {
            return primary;
        }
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
