namespace Doka.Graph;

internal sealed partial class GraphDurationContributionCursor
{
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
}
