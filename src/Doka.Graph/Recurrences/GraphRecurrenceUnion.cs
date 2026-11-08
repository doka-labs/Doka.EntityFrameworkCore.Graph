namespace Doka.Graph;

/// <summary>Owns ordered recurrence union, lookahead and source rows for both output adapters.</summary>
/// <remarks>The value owner transfers one reserved union row; it never copies retained ownership.</remarks>
internal struct GraphRecurrenceUnion
{
    private readonly GraphExecutionScope _execution;
    private readonly GraphTickRange _coverage;
    private readonly GraphRetainedRole _role;
    private readonly Int128? _hardEnd;
    private readonly bool _finite;
    private IGraphRecurrenceRangeSource? _source;
    private GraphRecurrenceSegment _current;
    private GraphRecurrenceSegment _lookahead;
    private Int128? _lastStart;
    private bool _hasCurrent;
    private bool _hasLookahead;
    private bool _hasLastStart;
    private bool _ended;

    /// <summary>Binds an ordered source without allocating another control object or reading a row.</summary>
    internal GraphRecurrenceUnion(
        IGraphRecurrenceRangeSource source,
        GraphTickRange coverage,
        GraphExecutionScope execution,
        bool finite,
        Int128? hardEnd = null
    )
    {
        _source = source;
        _coverage = coverage;
        _execution = execution;
        _finite = finite;
        _hardEnd = hardEnd;
        _role = finite
            ? GraphRetainedRole.Unclassified
            : GraphRetainedRole.AvailabilityWorkingRow;

        _ended = coverage.IsEmpty;
    }

    /// <summary>Gets the calendar source's exhaustion before its owner is disposed.</summary>
    internal readonly bool? CalendarSourceExhausted => _source is CalendarRecurrenceRangeSource calendar
        ? calendar.IsSourceExhausted
        : null;

    /// <summary>Closes the next connected selected union without applying consumer-specific cuts.</summary>
    internal bool MoveNext(
        CancellationToken cancellationToken
    )
    {
        if (_hasCurrent)
        {
            throw new InvalidOperationException("The previous recurrence union row has not been transferred.");
        }

        if (!_hasLookahead
            && !ReadSelected(cancellationToken))
        {
            return false;
        }

        _current = _lookahead;
        _lookahead = default;
        _hasLookahead = false;
        _hasCurrent = true;

        if (_finite && _current.End >= _coverage.EndExclusive)
        {
            _ended = true;
        }

        while (!_ended
            && _current.End is { } end
            && end < _coverage.EndExclusive)
        {
            _execution.Checkpoint(cancellationToken);

            if (!ReadSelected(cancellationToken))
            {
                break;
            }

            if (_lookahead.Start is { } start
                && start > end)
            {
                break;
            }

            if (_lookahead.End is null)
            {
                _current = new GraphRecurrenceSegment(_current.Start, null);
            }
            else if (_lookahead.End is { } nextEnd
                && nextEnd > end)
            {
                _current.ExtendEndTo(nextEnd);
            }

            ReleaseLookahead();

            if (_finite && _current.End >= _coverage.EndExclusive)
            {
                _ended = true;
            }
        }

        return true;
    }

    /// <summary>Transfers the single row reservation to its finite or true-bound output adapter.</summary>
    internal GraphRecurrenceSegment TakeCurrent()
    {
        if (!_hasCurrent)
        {
            throw new InvalidOperationException("No selected recurrence union row is ready.");
        }

        var selected = _current;
        _current = default;
        _hasCurrent = false;

        return selected;
    }

    /// <summary>Skips only source rows wholly covered by an already proved finite exception.</summary>
    internal void SkipBefore(
        long endExclusive,
        CancellationToken cancellationToken
    )
    {
        if (_hasLookahead && _lookahead.End <= endExclusive)
        {
            ReleaseLookahead();
        }

        _source?.SkipBeforeFor(endExclusive, cancellationToken);
    }

    private bool ReadSelected(
        CancellationToken cancellationToken
    )
    {
        while (!_ended
            && _source is { } source
            && source.HasNextFor(cancellationToken))
        {
            _execution.Checkpoint(cancellationToken);
            _execution.Retain(1, _role);
            _hasLookahead = true;
            _lookahead = source.ReadNextFor(cancellationToken);

            if (_hasLastStart && CompareStarts(_lookahead.Start, _lastStart) < 0)
            {
                throw new InvalidOperationException("Selected recurrence source ranges must be ordered by start.");
            }

            _lastStart = _lookahead.Start;
            _hasLastStart = true;

            if (_finite)
            {
                if (_lookahead.Start >= _coverage.EndExclusive)
                {
                    _ended = true;
                }
                else if (_lookahead.ClipTo(_coverage))
                {
                    return true;
                }
            }
            else
            {
                _execution.Observations?.RecordWork(GraphObservationMetric.AvailabilityWindowsScanned);

                if (_hardEnd is { } bound
                    && (_lookahead.End is null || _lookahead.End > bound))
                {
                    if (_lookahead.Start is { } start
                        && start >= bound)
                    {
                        _ended = true;
                        _execution.Observations?.RecordWork(GraphObservationMetric.AvailabilityPrefixDrops);
                    }
                    else
                    {
                        _lookahead = new GraphRecurrenceSegment(_lookahead.Start, bound);
                    }
                }

                if (!_ended)
                {
                    ObserveTrueRow();

                    return true;
                }
            }

            ReleaseLookahead();
        }

        _ended = true;

        return false;
    }

    private readonly void ObserveTrueRow()
    {
        if (_execution.Observations is not { } observations)
        {
            return;
        }

        observations.RecordWork(GraphObservationMetric.AvailabilityRowsCopied);

        if (_lookahead.Start is { } start)
        {
            var boundary = (BigInteger)start;
            observations.ObserveMagnitude(GraphObservationNumeric.TemporalBound, in boundary);
        }

        if (_lookahead.End is { } end)
        {
            var boundary = (BigInteger)end;
            observations.ObserveMagnitude(GraphObservationNumeric.TemporalBound, in boundary);
        }
    }

    private void ReleaseLookahead()
    {
        _lookahead = default;
        _hasLookahead = false;
        _execution.Release(1, _role);
    }

    /// <summary>Closes the source and all untransferred rows without replacing an earlier failure.</summary>
    internal Exception? Dispose(
        Exception? primary
    )
    {
        var source = _source;
        _source = null;

        if (!_finite
            && source is not null)
        {
            _execution.Observations?.RecordWork(GraphObservationMetric.CursorCleanups);
        }

        var failure = GraphReadCleanup.Capture(source, primary);
        var count = (_hasCurrent
                ? 1
                : 0)
            + (_hasLookahead
                ? 1
                : 0);

        _current = default;
        _lookahead = default;
        _hasCurrent = false;
        _hasLookahead = false;

        return count == 0
            ? failure
            : GraphReadCleanup.Release(_execution, count, failure, _role);
    }

    private static int CompareStarts(
        Int128? left,
        Int128? right
    ) => left switch
    {
        { } first => right switch
        {
            { } second => first.CompareTo(second),
            _ => 1,
        },
        _ => right switch
        {
            null => 0,
            _ => -1,
        },
    };
}
