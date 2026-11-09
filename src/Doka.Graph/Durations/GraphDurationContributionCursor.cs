namespace Doka.Graph;

/// <summary>Closes only the next proved raw-duration prefix over the shared original occurrence selectors.</summary>
internal sealed class GraphDurationContributionCursor : IGraphDurationContributionCursor
{
    private readonly PreparedCalendarRecurrence? _calendar;

    private readonly PriorityQueue<GraphDurationContribution, BigInteger?> _calendarRows = new(
        Comparer<BigInteger?>.Create(GraphRecurrenceContribution.CompareStarts));

    private readonly GraphTickRange _demand;
    private readonly IGraphJourneyAvailabilitySource? _exceptions;
    private readonly GraphExecutionScope _execution;
    private readonly PreparedGraphRecurrence? _periodic;
    private readonly List<GraphDurationContribution> _rows = [];
    private readonly List<PeriodicStream> _streams = [];
    private readonly GraphRecurringDurationTemplate _template;
    private CalendarOccurrenceCursor? _calendarCursor;
    private bool _calendarEnded;
    private bool _calendarReserved;
    private bool _capacityClosed;
    private bool _completed;
    private GraphRecurrenceCutCursor? _cuts;
    private bool _cutsReserved;
    private bool _disposed;
    private bool _initialized;
    private BigInteger _sweep;

    internal GraphDurationContributionCursor(
        GraphRecurringDurationTemplate template,
        PreparedGraphRecurrence? periodic,
        PreparedCalendarRecurrence? calendar,
        IGraphJourneyAvailabilitySource? exceptions,
        GraphTickRange demand,
        GraphExecutionScope execution
    )
    {
        _template = template;
        _periodic = periodic;
        _calendar = calendar;
        _exceptions = exceptions;
        _demand = demand;
        _execution = execution;
        _sweep = demand.StartInclusive;
        Coverage = new GraphJourneyTemporalCoverage(demand, demand.StartInclusive, false);
    }

    public GraphJourneyTemporalCoverage Coverage { get; private set; }

    public async ValueTask<GraphDurationContributionBatch?> ReadAsync(
        int maximumContributions,
        CancellationToken cancellationToken
    )
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumContributions);
        GraphDurationContributionBatch? output = null;

        try
        {
            _execution.Checkpoint(cancellationToken);

            if (Coverage.IsComplete)
            {
                return null;
            }

            if (!_initialized)
            {
                await InitializeAsync(cancellationToken)
                    .ConfigureAwait(false);
            }

            while (!_completed)
            {
                _execution.Checkpoint(cancellationToken);
                DropObsolete();
                var lower = NextRawLowerBound(cancellationToken);

                if (lower is { } nextRaw
                    && nextRaw <= _sweep)
                {
                    ConsumeRaw(cancellationToken);

                    continue;
                }

                var selected = FindActive();

                if (selected < 0)
                {
                    var next = lower;

                    // WHY: Scan stable retained-row slots in place while selecting the next sweep boundary.
                    // ReSharper disable once ForCanBeConvertedToForeach
                    for (var index = 0; index < _rows.Count; index++)
                    {
                        var start = _rows[index].Domain.StartInclusive;

                        if (start is { } future
                            && future > _sweep
                            && (next is null || future < next))
                        {
                            next = future;
                        }
                    }

                    if (next is null
                        || next >= _demand.EndExclusive)
                    {
                        _sweep = _demand.EndExclusive;
                        _completed = true;

                        break;
                    }

                    _sweep = next.Value;

                    continue;
                }

                var boundary = new BigInteger(_demand.EndExclusive);

                if (lower is { } futureStart
                    && futureStart < boundary)
                {
                    boundary = futureStart;
                }

                // WHY: Read each retained-row slot directly to bound this sweep by either endpoint.
                // ReSharper disable once ForCanBeConvertedToForeach
                for (var index = 0; index < _rows.Count; index++)
                {
                    var domain = _rows[index].Domain;

                    if (domain.StartInclusive is { } start
                        && start > _sweep
                        && start < boundary)
                    {
                        boundary = start;
                    }

                    if (domain.EndExclusive is { } end
                        && end > _sweep
                        && end < boundary)
                    {
                        boundary = end;
                    }
                }

                ValidatePrefix(selected, boundary, cancellationToken);
                var row = _rows[selected];
                output ??= new GraphDurationContributionBatch(_execution, maximumContributions);
                output.Append(row.Domain.StartInclusive, row.Domain.EndExclusive, row.Function, row.OriginShift);
                _sweep = boundary;
                _completed = _sweep == _demand.EndExclusive;
                DropObsolete();

                if (output.Count == maximumContributions)
                {
                    break;
                }
            }

            var sourceExhausted = _calendarCursor?.IsSourceExhausted ?? false;

            if (_completed)
            {
                GraphReadCleanup.Throw(
                    await DisposeOwnersAsync(null)
                        .ConfigureAwait(false));
            }

            // WHY: True row domains are not operational clamps. Only this prefix has closed every
            // possible overlapping source; consumers must carry this coverage with borrowed/raw facts.
            Coverage = new GraphJourneyTemporalCoverage(
                _demand,
                (long)_sweep,
                _completed,
                _completed && sourceExhausted);

            return output;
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

    private async ValueTask InitializeAsync(
        CancellationToken cancellationToken
    )
    {
        _initialized = true;

        if (_demand.IsEmpty)
        {
            _completed = true;

            return;
        }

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

        if (_periodic is { } rule)
        {
            InitializePeriodic(rule, cancellationToken);
        }
        else
        {
            _execution.Retain(1, GraphRetainedRole.TemporalContinuation);
            _calendarReserved = true;
            _calendarCursor = new CalendarOccurrenceCursor(
                _calendar!,
                GraphRecurrenceContribution.EffectiveCoverage(_demand, _calendar!.Bounds),
                _execution);
        }
    }

    private void InitializePeriodic(
        PreparedGraphRecurrence rule,
        CancellationToken cancellationToken
    )
    {
        var effective = GraphRecurrenceContribution.EffectiveCoverage(_demand, rule.Bounds);

        // WHY: Keep the checkpoint before indexed section access during preparation.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < _template.Sections.Length; index++)
        {
            _execution.Checkpoint(cancellationToken);
            var section = _template.Sections[index];
            _execution.Observations?.RecordWork(GraphObservationMetric.PreparedSectionsScanned);
            var joint = GraphRecurrenceContribution.Intersect(FromWindow(section.Window), FromWindow(rule.FirstWindow));

            if (joint is not { } domain)
            {
                continue;
            }

            var indices = GraphRecurrenceContribution.PeriodicIndices(
                rule,
                domain.StartInclusive is { } start
                    ? (Int128)start
                    : null,
                domain.EndExclusive is { } end
                    ? (Int128)end
                    : null,
                effective);

            if (indices.IsEmpty)
            {
                continue;
            }

            var connected = domain.StartInclusive is null
                || domain.EndExclusive is null
                || domain.EndExclusive - domain.StartInclusive >= rule.PeriodTicks;

            var analytic = section.Function.ChangeTicks == 0 && connected;

            if (!analytic
                && indices.Last is null)
            {
                if (HasSurvivingDemand(domain.StartInclusive, rule.Bounds, cancellationToken))
                {
                    throw new GraphDurationException(
                        section.Function.ChangeTicks > 0
                            ? GraphDurationFailureReason.NegativeDuration
                            : GraphDurationFailureReason.ConflictingSections);
                }

                continue;
            }

            _execution.Retain(1, GraphRetainedRole.TemporalContinuation);
            var observations = _execution.Observations;
            var capacity = observations is null
                ? 0
                : _streams.Capacity;

            var committed = false;
            Exception? failure = null;

            try
            {
                var stream = new PeriodicStream
                {
                    Analytic = analytic,
                    Domain = domain,
                    Function = section.Function,
                };

                if (analytic)
                {
                    var maximum = GraphRecurrenceContribution.LastPeriodicIndex(rule);
                    var unionEnd = domain.EndExclusive is { } last && maximum is { } lastIndex
                        ? last + (BigInteger)lastIndex * rule.PeriodTicks
                        : (BigInteger?)null;

                    stream.Domain = new GraphJourneyTemporalRange(domain.StartInclusive, unionEnd);
                }
                else
                {
                    stream.Occurrences = new UtcPeriodOccurrenceCursor(rule, indices, _execution);
                }

                _streams.Add(stream);
                committed = true;
                ObserveRaw(stream.Domain, stream.Function, BigInteger.Zero);
            }
            catch (Exception primary)
            {
                failure = primary;
            }
            finally
            {
                observations?.ChangeCapacity(GraphObservationStorage.DurationStreams, capacity, _streams.Capacity);
            }

            GraphReadCleanup.Throw(
                committed
                    ? failure
                    : GraphReadCleanup.Release(_execution, 1, failure, GraphRetainedRole.TemporalContinuation));
        }
    }

    private BigInteger? NextRawLowerBound(
        CancellationToken cancellationToken
    )
    {
        if (_periodic is { } rule)
        {
            BigInteger? minimum = null;

            // WHY: Visit retained stream slots directly, checking cancellation before each read.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < _streams.Count; index++)
            {
                _execution.Checkpoint(cancellationToken);
                var stream = _streams[index];

                var start = stream.Domain.StartInclusive is { } finite
                    ? finite
                    + (stream.Analytic
                        ? BigInteger.Zero
                        : (BigInteger)stream.Occurrences.NextIndex * rule.PeriodTicks)
                    : new BigInteger(_demand.StartInclusive);

                start = BigInteger.Max(start, _demand.StartInclusive);
                minimum = minimum is { } previous
                    ? BigInteger.Min(previous, start)
                    : start;
            }

            return minimum;
        }

        var lower = _calendarRows.TryPeek(out _, out var queued)
            ? queued
            : null;

        if (!_calendarEnded
            && _calendarCursor!.NextStartLowerBound(cancellationToken) is { } next)
        {
            var start = BigInteger.Max(next, _demand.StartInclusive);
            lower = lower is { } pending
                ? BigInteger.Min(pending, start)
                : start;
        }

        return lower;
    }

    private void ConsumeRaw(
        CancellationToken cancellationToken
    )
    {
        if (_periodic is { } rule)
        {
            ConsumePeriodicRaw(rule, cancellationToken);
        }
        else
        {
            ConsumeCalendarRaw(cancellationToken);
        }
    }

    /// <summary>Consumes one periodic stream occurrence while retaining its exact charged ownership.</summary>
    private void ConsumePeriodicRaw(
        PreparedGraphRecurrence rule,
        CancellationToken cancellationToken
    )
    {
        var selected = -1;
        BigInteger? minimum = null;

        // WHY: Retain the winning slot so consuming its final occurrence removes that exact stream.
        for (var index = 0; index < _streams.Count; index++)
        {
            var stream = _streams[index];

            var start = stream.Domain.StartInclusive is { } finite
                ? finite
                + (stream.Analytic
                    ? BigInteger.Zero
                    : (BigInteger)stream.Occurrences.NextIndex * rule.PeriodTicks)
                : new BigInteger(_demand.StartInclusive);

            if (selected < 0
                || start < minimum)
            {
                selected = index;
                minimum = start;
            }
        }

        var chosen = _streams[selected];
        _execution.Retain(1, GraphRetainedRole.DurationWorkingRow);
        Exception? failure = null;

        try
        {
            var shift = chosen.Analytic
                ? BigInteger.Zero
                : (BigInteger)chosen.Occurrences.ReadNextFor(cancellationToken)
                    .Position
                * rule.PeriodTicks;

            var domain = chosen.Analytic
                ? chosen.Domain
                : Shift(chosen.Domain, shift);

            var function = chosen.Function;
            _execution.Observations?.RecordWork(GraphObservationMetric.DurationRowsCopied);
            ObserveRaw(domain, function, shift);

            if (chosen.Analytic
                || !chosen.Occurrences.HasNextFor(cancellationToken))
            {
                _streams.RemoveAt(selected);
                _execution.Release(1, GraphRetainedRole.TemporalContinuation);
            }

            AddMasked(domain, function, shift, rule.Bounds, cancellationToken);
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        GraphReadCleanup.Throw(
            GraphReadCleanup.Release(
                _execution,
                1,
                failure,
                GraphRetainedRole.DurationWorkingRow));
    }

    /// <summary>Expands one calendar occurrence or consumes its earliest queued duration row.</summary>
    private void ConsumeCalendarRaw(
        CancellationToken cancellationToken
    )
    {
        var calendarLower = !_calendarEnded
            ? _calendarCursor!.NextStartLowerBound(cancellationToken)
            : null;

        if (calendarLower is { } nextStart
            && (!_calendarRows.TryPeek(out _, out var queuedStart) || (BigInteger)nextStart <= queuedStart))
        {
            if (!_calendarCursor!.HasOccurrenceFor(cancellationToken))
            {
                _calendarEnded = true;

                return;
            }

            _execution.Retain(1, GraphRetainedRole.CalendarOccurrence);
            Exception? failure = null;

            try
            {
                var occurrence = _calendarCursor.ReadOccurrenceFor(cancellationToken);

                // WHY: Charge the checkpoint and preparation work before reading each template section.
                // ReSharper disable once ForCanBeConvertedToForeach
                for (var index = 0; index < _template.Sections.Length; index++)
                {
                    _execution.Checkpoint(cancellationToken);
                    _execution.Observations?.RecordWork(GraphObservationMetric.PreparedSectionsScanned);
                    QueueCalendar(_template.Sections[index], occurrence);
                }
            }
            catch (Exception primary)
            {
                failure = primary;
            }

            GraphReadCleanup.Throw(
                GraphReadCleanup.Release(
                    _execution,
                    1,
                    failure,
                    GraphRetainedRole.CalendarOccurrence));

            return;
        }

        var row = _calendarRows.Dequeue();
        Exception? error = null;

        try
        {
            AddMasked(row.Domain, row.Function, row.OriginShift, _calendar!.Bounds, cancellationToken);
        }
        catch (Exception primary)
        {
            error = primary;
        }

        GraphReadCleanup.Throw(GraphReadCleanup.Release(_execution, 1, error, GraphRetainedRole.DurationWorkingRow));
    }

    private void QueueCalendar(
        GraphRawDurationSection section,
        GraphRecurrenceOccurrence occurrence
    )
    {
        _execution.Retain(1, GraphRetainedRole.DurationWorkingRow);
        var observations = _execution.Observations;
        var capacity = observations is null
            ? 0
            : _calendarRows.Capacity;

        var committed = false;
        Exception? failure = null;

        try
        {
            var shift = (BigInteger)occurrence.OriginalStart!.Value - _template.TemplateAnchorTicks;
            var original = new GraphJourneyTemporalRange(
                (BigInteger)occurrence.OriginalStart.Value,
                (BigInteger)occurrence.OriginalEnd!.Value);

            var joint = GraphRecurrenceContribution.Intersect(Shift(FromWindow(section.Window), shift), original);

            if (joint is { } domain
                && domain.Overlaps(_demand))
            {
                var row = new GraphDurationContribution(domain, section.Function, shift);
                _calendarRows.Enqueue(row, domain.StartInclusive);
                committed = true;
                observations?.RecordWork(GraphObservationMetric.DurationRowsCopied);
                ObserveRaw(domain, section.Function, shift);
            }
        }
        catch (Exception primary)
        {
            failure = primary;
        }
        finally
        {
            observations?.ChangeCapacity(GraphObservationStorage.DurationRows, capacity, _calendarRows.Capacity);
        }

        GraphReadCleanup.Throw(
            committed
                ? failure
                : GraphReadCleanup.Release(_execution, 1, failure, GraphRetainedRole.DurationWorkingRow));
    }

    private int FindActive()
    {
        // WHY: Return the retained-row position used by the subsequent interval agreement check.
        for (var index = 0; index < _rows.Count; index++)
        {
            if (_rows[index]
                .Domain
                .Contains(_sweep))
            {
                return index;
            }
        }

        return -1;
    }

    private void ValidatePrefix(
        int selected,
        BigInteger boundary,
        CancellationToken cancellationToken
    )
    {
        var first = _rows[selected];

        // WHY: Keep agreement checks indexed, with cancellation observed before each retained row is read.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < _rows.Count; index++)
        {
            _execution.Checkpoint(cancellationToken);
            var row = _rows[index];

            if (!row.Domain.Contains(_sweep))
            {
                continue;
            }

            GraphDurationArithmetic.EvaluateTicks(
                row.Function,
                row.Function.ChangeTicks < 0
                    ? boundary - 1
                    : _sweep,
                row.OriginShift);

            _execution.Observations?.RecordWork(GraphObservationMetric.DurationRowsValidated);
            var equal = boundary - _sweep == 1
                ? GraphDurationArithmetic.EqualAt(in first, in row, _sweep)
                : GraphDurationArithmetic.Equivalent(in first, in row);

            _execution.Observations?.RecordWork(GraphObservationMetric.DurationAgreementChecks);

            if (!equal)
            {
                throw new GraphDurationException(GraphDurationFailureReason.ConflictingSections);
            }
        }
    }

    private void DropObsolete()
    {
        // WHY: Descending removal cannot skip an unchecked row when retained slots shift.
        for (var index = _rows.Count - 1; index >= 0; index--)
        {
            if (_rows[index].Domain.EndExclusive is { } end
                && end <= _sweep)
            {
                _rows.RemoveAt(index);
                _execution.Release(1, GraphRetainedRole.DurationWorkingRow);
                _execution.Observations?.RecordWork(GraphObservationMetric.DurationPrefixDrops);
            }
        }
    }

    private bool HasSurvivingDemand(
        BigInteger? start,
        GraphRecurrenceBounds bounds,
        CancellationToken cancellationToken
    )
    {
        var position = BigInteger.Max(start ?? _demand.StartInclusive, _demand.StartInclusive);
        var end = BigInteger.Min(bounds.AvailabilityEndUtc?.Ticks ?? _demand.EndExclusive, _demand.EndExclusive);

        // WHY: Read only the indexed cut prefix needed to move the demand position to its end.
        for (var index = 0; _cuts is not null && index < _cuts.Count && position < end; index++)
        {
            _execution.Checkpoint(cancellationToken);
            var cut = _cuts.GetCut(index);

            if (cut.EndExclusive is { } cutEnd
                && cutEnd <= position)
            {
                continue;
            }

            if (cut.StartInclusive is { } cutStart
                && cutStart > position)
            {
                return true;
            }

            if (cut.EndExclusive is null)
            {
                return false;
            }

            position = BigInteger.Max(position, cut.EndExclusive.Value);
        }

        return position < end;
    }

    private void AddMasked(
        GraphJourneyTemporalRange domain,
        GraphDurationFunction function,
        BigInteger shift,
        GraphRecurrenceBounds bounds,
        CancellationToken cancellationToken
    )
    {
        if (bounds.AvailabilityEndUtc is { } hardEnd)
        {
            var clipped = GraphRecurrenceContribution.Intersect(
                domain,
                new GraphJourneyTemporalRange(null, hardEnd.Ticks));

            if (clipped is not { } positive)
            {
                return;
            }

            domain = positive;
        }

        if (!domain.Overlaps(_demand))
        {
            return;
        }

        var start = domain.StartInclusive;

        // WHY: Apply stored cuts in order while advancing one surviving start boundary.
        for (var index = 0; _cuts is not null && index < _cuts.Count; index++)
        {
            _execution.Checkpoint(cancellationToken);
            var cut = _cuts.GetCut(index);

            if (cut.EndExclusive is { } cutEnd
                && start is { } current
                && cutEnd <= current)
            {
                continue;
            }

            if (cut.StartInclusive is { } cutStart
                && domain.EndExclusive is { } end
                && cutStart >= end)
            {
                break;
            }

            if (GraphRecurrenceContribution.PrefixBeforeCut(
                start,
                domain.EndExclusive,
                cut.StartInclusive,
                out var prefixEnd))
            {
                Add(new GraphJourneyTemporalRange(start, prefixEnd), function, shift, cancellationToken);
            }

            if (cut.EndExclusive is null
                || GraphRecurrenceContribution.CompareEnds(cut.EndExclusive, domain.EndExclusive) >= 0)
            {
                return;
            }

            start = cut.EndExclusive;
        }

        Add(new GraphJourneyTemporalRange(start, domain.EndExclusive), function, shift, cancellationToken);
    }

    private void Add(
        GraphJourneyTemporalRange domain,
        GraphDurationFunction function,
        BigInteger shift,
        CancellationToken cancellationToken
    )
    {
        _execution.Checkpoint(cancellationToken);

        if (!domain.Overlaps(_demand))
        {
            return;
        }

        _execution.Retain(1, GraphRetainedRole.DurationWorkingRow);
        var observations = _execution.Observations;
        var capacity = observations is null
            ? 0
            : _rows.Capacity;

        try
        {
            _rows.Add(new GraphDurationContribution(domain, function, shift));
            observations?.RecordWork(GraphObservationMetric.DurationRowsCopied);
            ObserveRaw(domain, function, shift);
        }
        catch (Exception primary)
        {
            GraphReadCleanup.Throw(
                GraphReadCleanup.Release(
                    _execution,
                    1,
                    primary,
                    GraphRetainedRole.DurationWorkingRow));
        }
        finally
        {
            observations?.ChangeCapacity(GraphObservationStorage.DurationRows, capacity, _rows.Capacity);
        }
    }

    /// <summary>Measures only stored raw values; genuine infinite endpoints remain absent.</summary>
    private void ObserveRaw(
        GraphJourneyTemporalRange domain,
        GraphDurationFunction function,
        BigInteger origin
    )
    {
        if (_execution.Observations is not { } observations)
        {
            return;
        }

        if (domain.StartInclusive is { } start)
        {
            observations.ObserveMagnitude(GraphObservationNumeric.TemporalBound, in start);
        }

        if (domain.EndExclusive is { } end)
        {
            observations.ObserveMagnitude(GraphObservationNumeric.TemporalBound, in end);
        }

        observations.ObserveMagnitude(GraphObservationNumeric.DurationOrigin, in origin);
        var intercept = (BigInteger)function.Intercept;
        var change = new BigInteger(function.ChangeTicks);
        var elapsed = new BigInteger(function.ElapsedTicks);
        observations.ObserveMagnitude(GraphObservationNumeric.DurationCoefficient, in intercept);
        observations.ObserveMagnitude(GraphObservationNumeric.DurationCoefficient, in change);
        observations.ObserveMagnitude(GraphObservationNumeric.DurationCoefficient, in elapsed);
    }

    private static GraphJourneyTemporalRange FromWindow(
        GraphTimeWindow window
    ) => new(window.Start?.Ticks, window.End?.Ticks);

    private static GraphJourneyTemporalRange Shift(
        GraphJourneyTemporalRange domain,
        BigInteger offset
    ) => new(domain.StartInclusive + offset, domain.EndExclusive + offset);

    private async ValueTask<Exception?> DisposeOwnersAsync(
        Exception? primary
    )
    {
        var calendar = _calendarCursor;
        _calendarCursor = null;
        var cuts = _cuts;
        _cuts = null;

        if (calendar is not null)
        {
            _execution.Observations?.RecordWork(GraphObservationMetric.CursorCleanups);
        }

        var failure = GraphReadCleanup.Capture(calendar, primary);

        if (cuts is not null)
        {
            _execution.Observations?.RecordWork(GraphObservationMetric.CursorCleanups);
        }

        failure = await GraphReadCleanup
            .CaptureAsync(cuts, failure)
            .ConfigureAwait(false);

        var rows = _rows.Count + (long)_calendarRows.Count;
        var continuations = _streams.Count
            + (long)(_calendarReserved
                ? 1
                : 0)
            + (_cutsReserved
                ? 1
                : 0);

        var observations = _execution.Observations;
        var rowCapacity = observations is null
            ? 0
            : _rows.Capacity;

        var calendarCapacity = observations is null
            ? 0
            : _calendarRows.Capacity;

        var streamCapacity = observations is null
            ? 0
            : _streams.Capacity;

        _streams.Clear();
        _rows.Clear();
        _calendarRows.Clear();
        _calendarReserved = false;
        _cutsReserved = false;

        try
        {
            _rows.TrimExcess();
        }
        catch (Exception cleanup)
        {
            failure = GraphReadCleanup.Combine(failure, cleanup);
        }

        try
        {
            _streams.TrimExcess();
        }
        catch (Exception cleanup)
        {
            failure = GraphReadCleanup.Combine(failure, cleanup);
        }

        try
        {
            _calendarRows.TrimExcess();
        }
        catch (Exception cleanup)
        {
            failure = GraphReadCleanup.Combine(failure, cleanup);
        }

        if (!_capacityClosed)
        {
            // WHY: Actual trimming retries must survive failure, while active storage withdraws once.
            _capacityClosed = true;
            observations?.ChangeCapacity(GraphObservationStorage.DurationRows, rowCapacity, 0);
            observations?.ChangeCapacity(GraphObservationStorage.DurationRows, calendarCapacity, 0);
            observations?.ChangeCapacity(GraphObservationStorage.DurationStreams, streamCapacity, 0);
        }

        ReadOnlySpan<GraphRetainedRelease> releases =
        [
            new(rows, GraphRetainedRole.DurationWorkingRow),
            new(continuations, GraphRetainedRole.TemporalContinuation),
        ];

        return GraphReadCleanup.ReleaseMany(_execution, releases, failure);
    }

    /// <summary>Owns one original section's scalar index continuation, not a buffered occurrence relation.</summary>
    private sealed class PeriodicStream
    {
        internal bool Analytic;
        internal GraphJourneyTemporalRange Domain;
        internal GraphDurationFunction Function;
        internal UtcPeriodOccurrenceCursor Occurrences;
    }
}
