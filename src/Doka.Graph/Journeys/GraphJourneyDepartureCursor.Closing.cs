namespace Doka.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal sealed partial class GraphJourneyDepartureCursor<TNodeKey, TEdgeKey>
{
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
