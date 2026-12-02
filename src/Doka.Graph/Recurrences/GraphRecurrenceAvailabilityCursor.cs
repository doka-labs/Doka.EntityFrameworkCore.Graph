namespace Doka.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
/// <summary>Unites original selections and subtracts shared canonical cuts without losing true bounds.</summary>
internal sealed class GraphRecurrenceAvailabilityCursor : IGraphJourneyAvailabilityCursor
{
    private readonly PreparedCalendarRecurrence? _calendar;
    private readonly GraphTickRange _demand;
    private readonly IGraphJourneyAvailabilitySource? _exceptions;
    private readonly GraphExecutionScope _execution;
    private readonly PreparedGraphRecurrence? _periodic;
    private GraphJourneyTemporalRange _current;
    private int _cutIndex;
    private GraphRecurrenceCutCursor? _cuts;
    private bool _cutsReserved;
    private bool _disposed;
    private bool _hasCurrent;
    private bool _initialized;
    private GraphRecurrenceUnion _ranges;
    private bool _sourceReserved;

    internal GraphRecurrenceAvailabilityCursor(
        PreparedGraphRecurrence? periodic,
        PreparedCalendarRecurrence? calendar,
        IGraphJourneyAvailabilitySource? exceptions,
        GraphTickRange demand,
        GraphExecutionScope execution
    )
    {
        _periodic = periodic;
        _calendar = calendar;
        _exceptions = exceptions;
        _demand = demand;
        _execution = execution;
        Coverage = new GraphJourneyTemporalCoverage(demand, demand.StartInclusive, false);
    }

    public GraphJourneyTemporalCoverage Coverage { get; private set; }

    public async ValueTask<GraphJourneyWindowBatch?> ReadAsync(
        int maximumWindows,
        CancellationToken cancellationToken
    )
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumWindows);
        GraphJourneyWindowBatch? output = null;

        try
        {
            _execution.Checkpoint(cancellationToken);

            if (Coverage.IsComplete)
            {
                return null;
            }

            await InitializeAsync(cancellationToken)
                .ConfigureAwait(false);

            while (true)
            {
                _execution.Checkpoint(cancellationToken);

                if (!_hasCurrent
                    && !LoadUnion(cancellationToken))
                {
                    var exhausted = SourceExhausted();
                    GraphReadCleanup.Throw(
                        await DisposeOwnersAsync(null)
                            .ConfigureAwait(false));

                    Coverage = new GraphJourneyTemporalCoverage(_demand, _demand.EndExclusive, true, exhausted);

                    return output;
                }

                if (_cuts is null
                    || _cutIndex == _cuts.Count)
                {
                    output ??= new GraphJourneyWindowBatch(_execution, maximumWindows);
                    output.Append(_current.StartInclusive, _current.EndExclusive);
                    ReleaseCurrent();
                }
                else
                {
                    ApplyCut(_cuts, ref output, maximumWindows);
                }

                if (output?.Count == maximumWindows)
                {
                    var proven = ProvenUntil(output);
                    var complete = proven == _demand.EndExclusive;
                    var exhausted = complete && SourceExhausted();

                    if (complete)
                    {
                        GraphReadCleanup.Throw(
                            await DisposeOwnersAsync(null)
                                .ConfigureAwait(false));
                    }

                    Coverage = new GraphJourneyTemporalCoverage(_demand, proven, complete, exhausted);

                    return output;
                }
            }
        }
        catch (Exception primary)
        {
            var failure = GraphReadCleanup.Capture(output, primary);
            failure = await DisposeOwnersAsync(failure)
                .ConfigureAwait(false);

            _disposed = true;
            GraphReadCleanup.Throw(failure);

            throw;
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        GraphReadCleanup.Throw(
            await DisposeOwnersAsync(null)
                .ConfigureAwait(false));
    }

    /// <summary>Applies the next cut to the current union range, appending any uncut prefix.</summary>
    private void ApplyCut(
        GraphRecurrenceCutCursor cuts,
        ref GraphJourneyWindowBatch? output,
        int maximumWindows
    )
    {
        var cut = cuts.GetCut(_cutIndex++);

        if (cut.EndExclusive is { } cutEnd
            && _current.StartInclusive is { } start
            && cutEnd <= start)
        {
            return;
        }

        if (cut.StartInclusive is { } cutStart
            && _current.EndExclusive is { } end
            && cutStart >= end)
        {
            _cutIndex = cuts.Count;

            return;
        }

        if (GraphRecurrenceContribution.PrefixBeforeCut(
            _current.StartInclusive,
            _current.EndExclusive,
            cut.StartInclusive,
            out var prefixEnd))
        {
            output ??= new GraphJourneyWindowBatch(_execution, maximumWindows);
            output.Append(_current.StartInclusive, prefixEnd);
        }

        if (cut.EndExclusive is null
            || GraphRecurrenceContribution.CompareEnds(cut.EndExclusive, _current.EndExclusive) >= 0)
        {
            ReleaseCurrent();
        }
        else
        {
            _current = new GraphJourneyTemporalRange(cut.EndExclusive, _current.EndExclusive);
        }
    }

    private long ProvenUntil(
        GraphJourneyWindowBatch output
    )
    {
        var end = output[^1].EndExclusive;
        var proven = end is { } finite
            ? (long)BigInteger.Min(finite, _demand.EndExclusive)
            : _demand.EndExclusive;

        return Math.Max(proven, _demand.StartInclusive);
    }

    private async Task InitializeAsync(
        CancellationToken cancellationToken
    )
    {
        if (_initialized)
        {
            return;
        }

        _initialized = true;
        var bounds = _periodic?.Bounds ?? _calendar!.Bounds;
        var effective = GraphRecurrenceContribution.EffectiveCoverage(_demand, bounds);
        _execution.Retain(1, GraphRetainedRole.TemporalContinuation);
        _sourceReserved = true;
        IGraphRecurrenceRangeSource source = _periodic is { } periodic
            ? new UtcPeriodCursor(periodic, effective, _execution)
            : new CalendarRecurrenceRangeSource(_calendar!, effective, _execution);

        _ranges = new GraphRecurrenceUnion(
            source,
            effective,
            _execution,
            finite: false,
            bounds.AvailabilityEndUtc?.Ticks);

        if (_exceptions is not null)
        {
            _execution.Retain(1, GraphRetainedRole.TemporalContinuation);
            _cutsReserved = true;
            _cuts = await GraphRecurrenceCutCursor
                .OpenAsync(
                    _exceptions,
                    _demand,
                    _execution,
                    cancellationToken)
                .ConfigureAwait(false);

            await _cuts
                .PrepareAsync(cancellationToken)
                .ConfigureAwait(false);
        }
    }

    private bool LoadUnion(
        CancellationToken cancellationToken
    )
    {
        if (!_ranges.MoveNext(cancellationToken))
        {
            return false;
        }

        // WHY: The reservation is transferred, not duplicated. Subsequent arbitrary-precision
        // exception boundaries belong to this output adapter, not the raw Int128 source union.
        var selected = _ranges.TakeCurrent();
        _current = new GraphJourneyTemporalRange(
            selected.Start is { } start
                ? (BigInteger)start
                : null,
            selected.End is { } end
                ? (BigInteger)end
                : null);

        _hasCurrent = true;
        _cutIndex = 0;

        return true;
    }

    private bool SourceExhausted()
    {
        if (_ranges.CalendarSourceExhausted is { } exhausted)
        {
            return exhausted;
        }

        if (_periodic is not { } periodic
            || GraphRecurrenceContribution.LastPeriodicIndex(periodic) is not { } last)
        {
            return false;
        }

        return last < 0
            || (periodic.FirstWindow.End is { } end
                && end.Ticks + last * periodic.PeriodTicks <= _demand.EndExclusive);
    }

    private void ReleaseCurrent()
    {
        _current = default;
        _hasCurrent = false;
        _execution.Release(1, GraphRetainedRole.AvailabilityWorkingRow);
    }

    private async ValueTask<Exception?> DisposeOwnersAsync(
        Exception? primary
    )
    {
        var cuts = _cuts;
        _cuts = null;

        var failure = _ranges.Dispose(primary);

        if (cuts is not null)
        {
            _execution.Observations?.RecordWork(GraphObservationMetric.CursorCleanups);
        }

        failure = await GraphReadCleanup
            .CaptureAsync(cuts, failure)
            .ConfigureAwait(false);

        var continuations = (_sourceReserved
                ? 1
                : 0)
            + (_cutsReserved
                ? 1
                : 0);

        var rows = _hasCurrent
            ? 1
            : 0;

        _sourceReserved = false;
        _cutsReserved = false;
        _hasCurrent = false;
        _current = default;

        ReadOnlySpan<GraphRetainedRelease> releases =
        [
            new(continuations, GraphRetainedRole.TemporalContinuation),
            new(rows, GraphRetainedRole.AvailabilityWorkingRow),
        ];

        return GraphReadCleanup.ReleaseMany(_execution, releases, failure);
    }
}
