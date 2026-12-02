namespace Doka.EntityFrameworkCore.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
/// <summary>Shares exact finite/recurring coverage tests without a guessed expansion horizon.</summary>
internal static class GraphTemporalCoverage
{
    internal static async ValueTask<bool> RelatesAsync(
        GraphWindowSet windows,
        IReadOnlyList<GraphRelationalFeatureDecoding.PreparedRecurrence> recurrences,
        GraphWindowSet input,
        bool covers,
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    )
    {
        var count = checked(recurrences.Count + 1);
        execution.Retain(count);

        try
        {
            var sources = new IGraphJourneyAvailabilitySource[count];
            sources[0] = new GraphWindowSetAvailabilitySource(windows);

            for (var index = 0; index < recurrences.Count; index++)
            {
                var rule = recurrences[index];
                var cuts = rule.Exceptions.Count == 0
                    ? null
                    : new GraphWindowSetAvailabilitySource(rule.Exceptions);

                sources[index + 1] = rule.Periodic is { } periodic
                    ? new GraphRecurrenceAvailabilitySource(periodic, cuts)
                    : new GraphRecurrenceAvailabilitySource(rule.Calendar!, cuts);
            }

            var source = new GraphUnionAvailabilitySource(sources);

            for (var index = 0; index < input.Count; index++)
            {
                var demand = GraphTickRange.FromWindow(input[index]);

                if (demand.IsEmpty)
                {
                    continue;
                }

                var relation = await RelateAsync(source, demand, covers, execution, cancellationToken)
                    .ConfigureAwait(false);

                if (relation != covers)
                {
                    return relation;
                }
            }

            return covers;
        }
        finally
        {
            execution.Release(count);
        }
    }

    private static async ValueTask<bool> RelateAsync(
        GraphUnionAvailabilitySource source,
        GraphTickRange demand,
        bool covers,
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    )
    {
        IGraphJourneyAvailabilityCursor? cursor = null;
        Exception? failure = null;
        var result = covers;
        var prefix = demand.StartInclusive;
        GraphJourneyTemporalCoverage? previous = null;
        execution.Retain(1);

        try
        {
            cursor = await source
                .OpenAsync(demand, execution, cancellationToken)
                .ConfigureAwait(false);

            while (true)
            {
                using var batch = await cursor
                    .ReadAsync(1, cancellationToken)
                    .ConfigureAwait(false);

                cursor.Coverage.ValidateProgress(demand, previous, batch is null);
                previous = cursor.Coverage;

                if (batch is null)
                {
                    result = covers && prefix >= demand.EndExclusive;
                    break;
                }

                for (var index = 0; index < batch.Count; index++)
                {
                    var range = batch[index];

                    if (!range.Overlaps(demand))
                    {
                        continue;
                    }

                    if (!covers
                        || (range.StartInclusive is { } start && start > prefix))
                    {
                        result = !covers;
                        break;
                    }

                    if (range.EndExclusive is not { } end
                        || end >= demand.EndExclusive)
                    {
                        prefix = demand.EndExclusive;
                        break;
                    }

                    prefix = Math.Max(prefix, checked((long)end));
                }

                if ((!covers && result)
                    || (covers && (!result || prefix >= demand.EndExclusive)))
                {
                    break;
                }
            }
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = await GraphReadCleanup
            .CaptureAsync(cursor, failure)
            .ConfigureAwait(false);

        execution.Release(1);
        GraphReadCleanup.Throw(failure);

        return result;
    }

    internal static async ValueTask<bool> HasRecurringCoverageAsync(
        GraphDurationProfile profile,
        IReadOnlyList<GraphRelationalFeatureDecoding.PreparedRecurrence> recurrences,
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    )
    {
        if (recurrences.Count == 0)
        {
            return true;
        }

        using var domains = new GraphRetainedValueBuffer<GraphTimeWindow>(execution, 8);

        for (var index = 0; index < profile.Count; index++)
        {
            domains.Add(profile.GetWindow(index));
        }

        var uncovered = GraphWindowSet.Unbounded.Except(GraphWindowSet.Create(domains.Span));

        // WHY: Every requested range is an exact gap in the finite absolute profile on the
        // representable departure axis. There is no guessed recurrence expansion horizon.
        for (var gapIndex = 0; gapIndex < uncovered.Count; gapIndex++)
        {
            var demand = GraphTickRange.FromWindow(uncovered[gapIndex]);

            if (demand.IsEmpty)
            {
                continue;
            }

            // WHY: Keep ordered index access to evaluate configured recurrence rules in their stored order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var ruleIndex = 0; ruleIndex < recurrences.Count; ruleIndex++)
            {
                var rule = recurrences[ruleIndex];
                execution.Retain(2);
                GraphRecurrenceCursor? cursor = null;
                Exception? failure = null;
                var uncoveredAvailability = false;

                try
                {
                    var cuts = new GraphWindowSetExceptionSource(rule.Exceptions);
                    cursor = rule.Periodic is { } periodic
                        ? periodic.Open(demand, execution, cuts)
                        : rule.Calendar!.Open(demand, execution, cuts);

                    while (true)
                    {
                        using var batch = await cursor
                            .ReadNextAsync(1, cancellationToken)
                            .ConfigureAwait(false);

                        if (batch is null)
                        {
                            if (!cursor.Coverage.IsComplete
                                || cursor.Coverage.Requested != demand)
                            {
                                throw new InvalidOperationException(
                                    "A recurrence source did not prove the complete requested profile gap.");
                            }

                            break;
                        }

                        if (batch.Count != 0)
                        {
                            uncoveredAvailability = true;

                            break;
                        }
                    }
                }
                catch (Exception primary)
                {
                    failure = primary;
                }

                failure = await GraphReadCleanup
                    .CaptureAsync(cursor, failure)
                    .ConfigureAwait(false);

                execution.Release(2);
                GraphReadCleanup.Throw(failure);

                if (uncoveredAvailability)
                {
                    return false;
                }
            }
        }

        return true;
    }
}
