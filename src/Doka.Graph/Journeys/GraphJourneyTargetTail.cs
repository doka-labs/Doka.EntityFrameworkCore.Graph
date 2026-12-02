namespace Doka.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
// WHY: Release awaits owned asynchronous resources, such as readers, enumerators, sessions or cleanup commands, and
// keeps original and cleanup failures in order; a synchronous Dispose would have to block on that work, so the type
// offers only DisposeAsync.
/// <summary>Owns one bounded native query for a qualified true target tail, never a wide reached state.</summary>
internal sealed class GraphJourneyTargetTail : IAsyncDisposable
{
    private const int BatchSize = 128;
    private static readonly GraphTickRange s_demand = new(DateTime.MaxValue.Ticks, GraphTickRange.MaximumExclusive);
    private readonly GraphJourneyDiagnostics? _diagnostics;
    private readonly GraphExecutionScope _execution;
    private readonly IGraphJourneyAvailabilitySource _source;
    private readonly List<GraphJourneyTemporalRange> _windows = [];
    private GraphJourneyTemporalCoverage _coverage;
    private IGraphJourneyAvailabilityCursor? _cursor;
    private bool _cursorReserved;
    private bool _disposed;

    /// <summary>Binds a helper whose administration record has already been reserved by its consumer.</summary>
    internal GraphJourneyTargetTail(
        IGraphJourneyAvailabilitySource source,
        GraphExecutionScope execution,
        GraphJourneyDiagnostics? diagnostics
    )
    {
        _source = source;
        _execution = execution;
        _diagnostics = diagnostics;
        _coverage = new GraphJourneyTemporalCoverage(s_demand, s_demand.StartInclusive, false);
    }

    /// <summary>Gets completed proof only after the source cursor and its administration have closed.</summary>
    internal bool IsComplete { get; private set; }

    /// <summary>Gets whether delivered true domains can exclude otherwise relevant wide arrivals.</summary>
    internal bool HasCompleteGlobalTailProof => IsComplete && _coverage.HasCompleteGlobalTailProof;

    /// <summary>Gets sticky cleanup failure separately from the exception's optional-stop classification.</summary>
    internal bool CleanupFailed { get; private set; }

    /// <summary>Borrows completed true domains synchronously while this owner remains alive.</summary>
    internal ReadOnlySpan<GraphJourneyTemporalRange> Windows
    {
        get
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            return IsComplete
                ? CollectionsMarshal.AsSpan(_windows)
                : throw new InvalidOperationException("Target-tail domains are not yet proved complete.");
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        var failure = await CloseCursorAsync(null)
            .ConfigureAwait(false);

        GraphReadCleanup.Throw(ReleaseWindows(failure));
    }

    /// <summary>Reads at most one bounded source batch; domain analysis remains the consumer's charged work.</summary>
    internal async ValueTask<bool> ReadAsync(
        CancellationToken cancellationToken
    )
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _execution.Checkpoint(cancellationToken);

        if (IsComplete)
        {
            return true;
        }

        GraphJourneyWindowBatch? batch = null;

        try
        {
            if (_cursor is null)
            {
                _execution.Retain(1, GraphRetainedRole.SourceCursor);
                _cursorReserved = true;

                if (_diagnostics is not null)
                {
                    _diagnostics.TemporalOpens++;
                }

                _execution.Observations?.RecordWork(GraphObservationMetric.AvailabilitySourceOpens);
                _cursor = await _source
                    .OpenAsync(s_demand, _execution, cancellationToken)
                    .ConfigureAwait(false);

                var initial = _cursor.Coverage;
                initial.ValidateProgress(s_demand, _coverage, false);
                _coverage = initial;
            }

            _execution.Observations?.RecordWork(GraphObservationMetric.AvailabilitySourceReads);
            batch = await _cursor
                .ReadAsync(BatchSize, cancellationToken)
                .ConfigureAwait(false);

            if (_diagnostics is not null)
            {
                _diagnostics.SourceReads++;
            }

            _execution.Observations?.RecordWork(
                batch is null
                    ? GraphObservationMetric.AvailabilitySourceEofs
                    : GraphObservationMetric.AvailabilityRowsReturned,
                batch?.Count ?? 1);

            var current = _cursor.Coverage;
            current.ValidateProgress(s_demand, _coverage, batch is null);

            if (batch is not null)
            {
                for (var index = 0; index < batch.Count; index++)
                {
                    _execution.Checkpoint(cancellationToken);
                    Add(batch[index]);
                }
            }

            _coverage = current;
            var failure = GraphReadCleanup.Capture(batch, null);
            batch = null;
            CleanupFailed |= failure is not null;
            GraphReadCleanup.Throw(failure);

            if (!_coverage.IsComplete)
            {
                return false;
            }

            // WHY: No proof escapes a source whose required cleanup can still fail.
            GraphReadCleanup.Throw(
                await CloseCursorAsync(null)
                    .ConfigureAwait(false));

            IsComplete = true;

            return true;
        }
        catch (Exception primary)
        {
            var failure = GraphReadCleanup.Capture(batch, primary);
            CleanupFailed |= !ReferenceEquals(primary, failure);
            failure = await CloseCursorAsync(failure)
                .ConfigureAwait(false);

            failure = ReleaseWindows(failure);
            _disposed = true;
            GraphReadCleanup.Throw(failure);

            throw;
        }
    }

    private void Add(
        GraphJourneyTemporalRange window
    )
    {
        _execution.Retain(1, GraphRetainedRole.TailWindowRow);
        var capacity = _windows.Capacity;

        try
        {
            _windows.Add(window);
            _execution.Observations?.RecordWork(GraphObservationMetric.AvailabilityRowsCopied);
        }
        catch (Exception primary)
        {
            GraphReadCleanup.Throw(GraphReadCleanup.Release(_execution, 1, primary, GraphRetainedRole.TailWindowRow));

            throw;
        }
        finally
        {
            _execution.Observations?.ChangeCapacity(
                GraphObservationStorage.TargetTailRows,
                capacity,
                _windows.Capacity);
        }
    }

    private async ValueTask<Exception?> CloseCursorAsync(
        Exception? primary
    )
    {
        if (_cursor is not null)
        {
            _execution.Observations?.RecordWork(GraphObservationMetric.CursorCleanups);
        }

        var failure = await GraphReadCleanup
            .CaptureAsync(_cursor, primary)
            .ConfigureAwait(false);

        _cursor = null;

        if (_cursorReserved)
        {
            _cursorReserved = false;
            failure = GraphReadCleanup.Release(_execution, 1, failure, GraphRetainedRole.SourceCursor);
        }

        CleanupFailed |= !ReferenceEquals(primary, failure);

        return failure;
    }

    private Exception? ReleaseWindows(
        Exception? primary
    )
    {
        var count = _windows.Count;
        _windows.Clear();
        _execution.Observations?.ChangeCapacity(GraphObservationStorage.TargetTailRows, _windows.Capacity, 0);
        var failure = GraphReadCleanup.Release(_execution, count, primary, GraphRetainedRole.TailWindowRow);
        CleanupFailed |= !ReferenceEquals(primary, failure);

        return failure;
    }
}
