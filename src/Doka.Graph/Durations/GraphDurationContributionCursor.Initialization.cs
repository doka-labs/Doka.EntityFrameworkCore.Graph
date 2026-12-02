namespace Doka.Graph;

internal sealed partial class GraphDurationContributionCursor
{
    private async Task InitializeAsync(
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

            AddPeriodicStream(rule, domain, section.Function, analytic, indices);
        }
    }

    /// <summary>Retains one periodic duration stream, analytic over its union or enumerated by occurrence.</summary>
    private void AddPeriodicStream(
        PreparedGraphRecurrence rule,
        GraphJourneyTemporalRange domain,
        GraphDurationFunction function,
        bool analytic,
        GraphPeriodicIndexRange indices
    )
    {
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
                Function = function,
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
