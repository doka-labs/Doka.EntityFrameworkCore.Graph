namespace Doka.Graph;

/// <summary>Orders selected calendar windows before the common clipping, union and exception pipeline.</summary>
internal class CalendarOccurrenceCursor : IDisposable
{
    private readonly GraphTickRange _coverage;
    private readonly GraphExecutionScope _execution;
    private readonly CalendarPatternCursor _pattern;
    private readonly PriorityQueue<GraphRecurrenceOccurrence, Int128> _pending = new();
    private readonly CalendarClockResolver _resolver;
    private readonly PreparedCalendarRecurrence _rule;
    private bool _disposed;
    private bool _positionsComplete;
    private bool _sourceExhausted;
    private long _validOccurrences;

    /// <summary>Creates operation-local scalar and queue owners without expanding a calendar prefix.</summary>
    internal CalendarOccurrenceCursor(
        PreparedCalendarRecurrence rule,
        GraphTickRange coverage,
        GraphExecutionScope execution
    )
    {
        _rule = rule;
        _coverage = coverage;
        _execution = execution;
        _pattern = new CalendarPatternCursor(rule, coverage.StartInclusive);
        _resolver = new CalendarClockResolver(rule.Zone, execution);
        _positionsComplete = coverage.StartInclusive == coverage.EndExclusive;
    }

    internal bool IsSourceExhausted => _sourceExhausted && _pending.Count == 0;

    /// <summary>Proves the next UTC minimum while owning every necessary lookahead window.</summary>
    public bool HasNext
    {
        get
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            return EnsureReady(CancellationToken.None);
        }
    }

    /// <summary>Clears all pending payloads and attempts resolver cleanup even after an accounting failure.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        var capacity = _execution.Observations is null
            ? 0
            : _pending.Capacity;

        var count = _pending.Count;
        _pending.Clear();
        var failure = count == 0
            ? null
            : GraphReadCleanup.Release(_execution, count, null, GraphRetainedRole.CalendarOccurrence);

        try
        {
            // WHY: Explicit disposal also drops the operation's backing buffer when the cursor
            // itself remains referenced after cleanup; clearing only the count would retain it.
            _pending.TrimExcess();
        }
        catch (Exception cleanup)
        {
            failure = GraphReadCleanup.Combine(failure, cleanup);
        }

        _execution.Observations?.ChangeCapacity(GraphObservationStorage.CalendarPending, capacity, 0);
        failure = GraphReadCleanup.Capture(_resolver, failure);
        GraphReadCleanup.Throw(failure);
    }

    /// <summary>Bounds every unread selected start without resolving a later missing-day/clock error.</summary>
    internal Int128? NextStartLowerBound(
        CancellationToken cancellationToken
    )
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _execution.Checkpoint(cancellationToken);
        Int128? pending = _pending.TryPeek(out _, out var minimum)
            ? minimum
            : null;

        if (_positionsComplete || !_pattern.TryPeekLowerDate(out var date))
        {
            return pending;
        }

        var future = (Int128)date.Ticks + _rule.LocalStartTicks - _rule.Zone.MaximumOffsetTicks;

        return true switch
        {
            _ when future >= _coverage.EndExclusive
                || (_rule.Bounds.LastWindowStartUtc is { } last && future > last.Ticks) => pending,
            _ => (Int128?)(true switch
            {
                _ when pending is { } earlier => Int128.Min(earlier, future),
                _ => future,
            }),
        };
    }

    /// <summary>Observes this demand inside the complete prefix and native clock-map proof.</summary>
    internal bool HasOccurrenceFor(
        CancellationToken cancellationToken
    )
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        return EnsureReady(cancellationToken);
    }

    /// <summary>Transfers a reserved minimum while keeping any required source work cancelable.</summary>
    internal GraphRecurrenceOccurrence ReadOccurrenceFor(
        CancellationToken cancellationToken
    )
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (!EnsureReady(cancellationToken))
        {
            throw new InvalidOperationException("The calendar source has no next selected window.");
        }

        var pending = _pending.Dequeue();
        var failure = GraphReadCleanup.Release(_execution, 1, null, GraphRetainedRole.CalendarOccurrence);
        GraphReadCleanup.Throw(failure);

        return pending;
    }

    /// <summary>Drops proved excluded pending windows while preserving the rule-global Count position.</summary>
    internal void SkipOccurrencesBefore(
        long endExclusive
    ) => SkipOccurrencesBeforeFor(endExclusive, CancellationToken.None);

    /// <summary>Observes the current demand during pending-prefix cleanup without changing Count.</summary>
    internal void SkipOccurrencesBeforeFor(
        long endExclusive,
        CancellationToken cancellationToken
    )
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        // WHY: UTC starts are ordered, but ends need not be. Only the current minimum can be
        // removed without another index, and unresolved Count positions cannot be rank-skipped.
        while (_pending.TryPeek(out var next, out _)
            && next.OriginalEnd <= endExclusive)
        {
            _execution.Checkpoint(cancellationToken);
            _pending.Dequeue();
            _execution.Observations?.RecordWork(GraphObservationMetric.AvailabilityPrefixDrops);
            var failure = GraphReadCleanup.Release(_execution, 1, null, GraphRetainedRole.CalendarOccurrence);
            GraphReadCleanup.Throw(failure);
        }
    }

    /// <summary>Uses a coefficient lower bound to prove ordering without inspecting positions beyond Count.</summary>
    private bool EnsureReady(
        CancellationToken cancellationToken
    )
    {
        while (true)
        {
            _execution.Checkpoint(cancellationToken);

            if (_positionsComplete)
            {
                return _pending.Count != 0;
            }

            if (!_pattern.TryPeekLowerDate(out var date))
            {
                _positionsComplete = true;
                _sourceExhausted = true;

                continue;
            }

            var futureStart = (Int128)date.Ticks + _rule.LocalStartTicks - _rule.Zone.MaximumOffsetTicks;

            // WHY: Every chosen inverse is local minus an actual coefficient. Both gap
            // replacements move local time forward, so unresolved starts cannot beat this bound.
            if (_pending.TryPeek(out _, out var minimum)
                && minimum <= futureStart)
            {
                return true;
            }

            if (futureStart >= _coverage.EndExclusive
                || (_rule.Bounds.LastWindowStartUtc is { } last && futureStart > last.Ticks))
            {
                _positionsComplete = true;

                continue;
            }

            if (_rule.Bounds.OccurrenceCount is null
                && date.Ticks + _rule.MaximumBoundaryOffsetTicks <= _coverage.StartInclusive)
            {
                // WHY: The clamped date is the last possible date of an absent target day.
                // Every needed start/end is already past coverage, so no clock or missing-day
                // resolution is required. Count-bearing rules still validate their global prefix.
                _pattern.SkipProvedPastPosition();

                continue;
            }

            ReadPosition(cancellationToken);
        }
    }

    /// <summary>Counts one fully validated logical position before any contribution bound or later union.</summary>
    private void ReadPosition(
        CancellationToken cancellationToken
    )
    {
        var position = _pattern.Position;
        _execution.Observations?.RecordWork(GraphObservationMetric.CalendarPositionsExamined);

        if (!_pattern.TryReadDate(out var localDate))
        {
            _positionsComplete = true;

            return;
        }

        if (localDate is not { } date)
        {
            return;
        }

        var occurrence = CalendarWindowComposer.Compose(_rule, date, _resolver, _execution, cancellationToken);
        Exception? failure = null;

        try
        {
            if (occurrence.Count > 0)
            {
                _validOccurrences++;

                if (GraphRecurrenceContribution.AcceptOccurrence(_validOccurrences, _rule.Bounds))
                {
                    _execution.Observations?.RecordWork(GraphObservationMetric.CalendarOccurrencesAccepted);

                    // ReSharper disable once ForCanBeConvertedToForeach
                    // WHY: Read scalar boundaries from the inline owner without a window array or iterator.
                    for (var index = 0; index < occurrence.Count; index++)
                    {
                        Enqueue(
                            position,
                            occurrence.PartnerAt(index),
                            occurrence.StartAt(index),
                            occurrence.EndAt(index));
                    }
                }

                if (_rule.Bounds.OccurrenceCount is { } limit
                    && _validOccurrences >= limit)
                {
                    _positionsComplete = true;
                    _sourceExhausted = true;
                }
            }
        }
        catch (Exception error)
        {
            failure = error;
        }

        failure = occurrence.Release(failure);
        GraphReadCleanup.Throw(failure);
    }

    /// <summary>Reserves a distinct pending copy before constructing it and compensates failed insertion.</summary>
    private void Enqueue(
        long position,
        int partner,
        Int128 start,
        Int128 end
    )
    {
        if (!GraphRecurrenceContribution.AcceptOriginalStart(start, _rule.Bounds)
            || end <= _coverage.StartInclusive
            || start >= _coverage.EndExclusive)
        {
            return;
        }

        _execution.Retain(1, GraphRetainedRole.CalendarOccurrence);
        var observations = _execution.Observations;
        var capacity = observations is null
            ? 0
            : _pending.Capacity;

        try
        {
            _pending.Enqueue(
                new GraphRecurrenceOccurrence(
                    _rule,
                    position,
                    _rule.Bounds.OccurrenceCount is null
                        ? null
                        : _validOccurrences,
                    partner,
                    start,
                    end),
                start);
        }
        catch (Exception error)
        {
            GraphReadCleanup.Throw(
                GraphReadCleanup.Release(
                    _execution,
                    1,
                    error,
                    GraphRetainedRole.CalendarOccurrence));
        }
        finally
        {
            observations?.ChangeCapacity(GraphObservationStorage.CalendarPending, capacity, _pending.Capacity);
        }
    }
}
