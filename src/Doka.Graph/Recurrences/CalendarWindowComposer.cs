namespace Doka.Graph;

/// <summary>Composes only explicitly selected boundary partners; it never builds a Cartesian product.</summary>
internal static class CalendarWindowComposer
{
    /// <summary>Resolves a selected local date into owned positive windows or the original classified error.</summary>
    internal static CalendarResolvedOccurrence Compose(
        PreparedCalendarRecurrence rule,
        DateTime localDate,
        CalendarClockResolver resolver,
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    )
    {
        var starts = default(CalendarClockCandidates);
        var ends = default(CalendarClockCandidates);
        var result = new CalendarResolvedOccurrence(execution);
        Exception? failure = null;

        try
        {
            var start = LocalBoundary(localDate, rule.LocalStartTicks);
            starts = resolver.Resolve(start, rule.Resolution, cancellationToken);

            if (starts.Count != 0)
            {
                switch (rule.Window)
                {
                    case GraphCalendarWindow.StartWithDuration duration:
                        AddDuration(ref result, ref starts, duration.Duration.Ticks, rule.GeneratedWindowPolicy);

                        break;
                    case GraphCalendarWindow.LocalBoundaries boundaries:
                        var end = LocalBoundary(
                            localDate,
                            (Int128)boundaries.EndDayOffset * TimeSpan.TicksPerDay + boundaries.End.Ticks);

                        ends = resolver.Resolve(end, rule.Resolution, cancellationToken);
                        AddBoundaries(
                            ref result,
                            ref starts,
                            ref ends,
                            boundaries.Pairing ?? GraphBoundaryPairing.Corresponding,
                            rule.GeneratedWindowPolicy);

                        break;
                    default:
                        throw new InvalidOperationException("A prepared calendar window must be supported.");
                }
            }
        }
        catch (Exception error)
        {
            failure = error;
        }

        failure = ends.Release(failure);
        failure = starts.Release(failure);

        if (failure is not null)
        {
            failure = result.Release(failure);
            GraphReadCleanup.Throw(failure);
        }

        return result;
    }

    /// <summary>Pairs sorted candidates by outer bounds or corresponding rank, sharing unique partners.</summary>
    internal static void AddBoundaries(
        ref CalendarResolvedOccurrence result,
        ref CalendarClockCandidates starts,
        ref CalendarClockCandidates ends,
        GraphBoundaryPairing pairing,
        GraphGeneratedWindowPolicy generatedPolicy
    )
    {
        if (starts.Count == 0
            || ends.Count == 0)
        {
            return;
        }

        if (pairing is GraphBoundaryPairing.Outer)
        {
            result.Add(starts[0], ends[ends.Count - 1], generatedPolicy);

            return;
        }

        var count = Math.Max(starts.Count, ends.Count);

        // WHY: UTC rank, rather than input order, defines the two selected partners. A unique
        // boundary is shared; the cross pairs are never constructed or passed to validation.
        for (var index = 0; index < count; index++)
        {
            result.Add(
                starts[starts.Count == 1
                    ? 0
                    : index],
                ends[ends.Count == 1
                    ? 0
                    : index],
                generatedPolicy);
        }
    }

    /// <summary>Adds elapsed ticks on the UTC axis without resolving a fictitious local end.</summary>
    private static void AddDuration(
        ref CalendarResolvedOccurrence result,
        ref CalendarClockCandidates starts,
        long durationTicks,
        GraphGeneratedWindowPolicy generatedPolicy
    )
    {
        for (var index = 0; index < starts.Count; index++)
        {
            result.Add(starts[index], (Int128)starts[index] + durationTicks, generatedPolicy);
        }
    }

    /// <summary>Constructs a needed local boundary only after wide range validation.</summary>
    private static DateTime LocalBoundary(
        DateTime localDate,
        Int128 offset
    )
    {
        var ticks = localDate.Ticks + offset;

        if (ticks < 0
            || ticks > DateTime.MaxValue.Ticks)
        {
            throw new GraphRecurrenceException(
                GraphRecurrenceFailureReason.ClockRange,
                "A needed declared local calendar boundary is outside the DateTime axis.",
                nameof(offset));
        }

        return new DateTime((long)ticks, DateTimeKind.Unspecified);
    }
}
