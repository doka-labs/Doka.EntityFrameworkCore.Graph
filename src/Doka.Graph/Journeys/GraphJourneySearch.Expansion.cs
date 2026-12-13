namespace Doka.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal sealed partial class GraphJourneySearch<TGraphKey, TNodeKey, TEdgeKey>
{
    private async ValueTask<bool> ExpandAsync(
        StateWork work,
        CancellationToken cancellationToken
    )
    {
        _execution.Checkpoint(cancellationToken);

        if (!State.Borrow(work.Parent)
                .IsInitial
            && _source.NodeComparer.Equals(
                State.Borrow(work.Parent)
                    .Node.Inspection.CanonicalKey,
                _target))
        {
            Candidate(work.Parent);

            return false;
        }

        if (_diagnostics is not null)
        {
            _diagnostics.Expanded++;
        }

        await AddAsync(
                new DiscoveryWork(
                    _source,
                    _direction,
                    _execution,
                    State,
                    work.Parent,
                    Lower(work.Parent),
                    _diagnostics),
                cancellationToken)
            .ConfigureAwait(false);

        return false;
    }

    private async ValueTask<bool> DiscoverAsync(
        DiscoveryWork work,
        CancellationToken cancellationToken
    )
    {
        if (!await work
            .MoveNextAsync(cancellationToken)
            .ConfigureAwait(false))
        {
            return false;
        }

        if (_delayDeadline is { } deadline
            && !GraphJourneyDelay.CanShift(in work.Current, deadline))
        {
            // WHY: One unqualified alternative can beat even a complete incumbent at an earlier start.
            // Discard the entire restricted search before resuming the original departure domain.
            _delayUnproved = true;

            return false;
        }

        await QualifyTargetArrivalAsync(work, cancellationToken)
            .ConfigureAwait(false);

        if (TargetArrivalExcluded)
        {
            return false;
        }

        var departure = new GraphJourneyDepartureCursor<TNodeKey, TEdgeKey>(
            _execution,
            State,
            work.Parent,
            Lower(work.Parent),
            in work.Current,
            _request,
            _source.Rules,
            _source.NodeComparer,
            _direction,
            _target,
            _boundaries,
            _diagnostics,
            _translation);

        await AddAsync(departure, cancellationToken)
            .ConfigureAwait(false);

        return true;
    }

    private async Task QualifyTargetArrivalAsync(
        DiscoveryWork work,
        CancellationToken cancellationToken
    )
    {
        if (_targetArrivalQualificationAttempted
            || (_reductions & GraphJourneyReduction.R6) == 0
            || _request.StartMode is not GraphJourneyStartMode.AtOrAfter
            || _request.Objective is not GraphJourneyObjective.EarliestArrival
            || !State.Borrow(work.Parent)
                .IsInitial)
        {
            return;
        }

        var arc = work.Current.Arc;

        if (!arc.IsNodeAdmitted
            || !arc.IsEdgeAdmitted
            || _source.NodeComparer.Equals(arc.Neighbor, _target))
        {
            return;
        }

        _targetArrivalQualificationAttempted = true;

        if (_source.IsTimeTranslationInvariant)
        {
            return;
        }

        var floor = await GraphJourneyContinuation
            .EarliestTargetArrivalAsync(
                _source,
                _target,
                _request.ReferenceTimeUtc.Ticks,
                _request.LatestArrivalUtc?.Ticks ?? DateTime.MaxValue.Ticks,
                _direction,
                _execution,
                _diagnostics,
                cancellationToken)
            .ConfigureAwait(false);

        if (floor > _request.ReferenceTimeUtc.Ticks)
        {
            BigInteger qualified = floor;

            if (floor <= (_request.LatestArrivalUtc?.Ticks ?? DateTime.MaxValue.Ticks))
            {
                _agenda.RaiseArrivalFloor(qualified);
            }

            _targetArrivalFloor = qualified;
        }
    }

    private async ValueTask<bool> PrepareAsync(
        GraphJourneyDepartureCursor<TNodeKey, TEdgeKey> cursor,
        CancellationToken cancellationToken
    )
    {
        var result = await cursor
            .ReadAsync(cancellationToken)
            .ConfigureAwait(false);

        if (result is GraphJourneyDepartureProgress.Completed)
        {
            return false;
        }

        if (result is GraphJourneyDepartureProgress.Wide)
        {
            await AddAsync(cursor.TakeWide(), cancellationToken)
                .ConfigureAwait(false);
        }

        if (result is GraphJourneyDepartureProgress.Interval)
        {
            var interval = new IntervalWork(
                _execution,
                State,
                cursor.Parent,
                cursor.Priority,
                in cursor.Current,
                _request,
                _diagnostics,
                _reductions);

            Exception? failure = null;

            try
            {
                interval.Prepare(false);
                ClampPriority(interval);
                _agenda.Add(interval);
            }
            catch (Exception primary)
            {
                failure = await GraphReadCleanup
                    .CaptureAsync(interval, primary)
                    .ConfigureAwait(false);
            }

            failure = cursor.ConsumeCurrent(failure);
            GraphReadCleanup.Throw(failure);
        }

        return true;
    }

    private async ValueTask<bool> TraverseAsync(
        IntervalWork work,
        CancellationToken cancellationToken
    )
    {
        if (work.NeedsPreparation)
        {
            work.Prepare(true);
        }

        ClampPriority(work);

        var index = Submit(work, out var remainingDominated);

        if (index >= 0)
        {
            Exception? failure = null;

            try
            {
                await AddAsync(new StateWork(_execution, State, index, Priority(index)), cancellationToken)
                    .ConfigureAwait(false);

                State.Prune(index);

                if (_source.NodeComparer.Equals(
                    State.Borrow(index)
                        .Node.Inspection.CanonicalKey,
                    _target))
                {
                    Candidate(index);
                }
            }
            catch (Exception primary)
            {
                failure = primary;
            }

            GraphReadCleanup.Throw(State.CaptureRelease(index, failure));
        }

        // WHY: R2 must retire the deferred family, not just its generated labels. A feasible
        // endpoint rejected by TryAdd already has an equivalent or simulating retained prefix;
        // continuation simulation composes, so its family proof remains valid as well.
        if (remainingDominated)
        {
            return false;
        }

        if (AdvanceDecision(work, index) is { } decided)
        {
            return decided;
        }

        var next = work.Interval.Edge.Target;

        var continuation = await GraphJourneyContinuation
            .FindAsync(
                _source,
                next.Inspection.CanonicalKey,
                work.Interval.Range,
                work.Interval.Duration,
                State.Borrow(work.Parent)
                    .IsInitial
                && _request.Objective is GraphJourneyObjective.Fastest,
                _direction,
                _execution,
                _diagnostics,
                earliestAvailabilityPrefix: false,
                cancellationToken)
            .ConfigureAwait(false);

        if (continuation is not { } allowed)
        {
            return false;
        }

        work.RestrictContinuation(allowed);

        return true;
    }
}
