namespace Doka.Graph;

internal sealed partial class GraphJourneyDepartureCursor<TNodeKey, TEdgeKey>
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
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
}
