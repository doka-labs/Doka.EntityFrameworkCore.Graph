namespace Doka.Graph.Tests;

/// <summary>Provides literal interval and tiny-domain oracles independent of production cut arithmetic.</summary>
internal static class CalendarReferenceOracle
{
    /// <summary>Inverts only the supplied literal intervals, without any framework rule selectors.</summary>
    internal static long[] Invert(
        long local,
        ReadOnlySpan<OffsetInterval> intervals
    )
    {
        var result = new List<long>();

        foreach (var interval in intervals)
        {
            var utc = (Int128)local - interval.Offset;

            if (utc >= interval.Start
                && utc < interval.End
                && utc >= 0
                && utc <= DateTime.MaxValue.Ticks)
            {
                result.Add((long)utc);
            }
        }

        result.Sort();

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        return result.ToArray();
    }

    /// <summary>Creates a declared 2026 test clock with fixed March and October transitions.</summary>
    internal static TimeZoneInfo Seasonal(
        int standardMinutes = 60,
        int daylightMinutes = 60
    )
    {
        var start = TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, 2, 0, 0), 3, 29);
        var end = TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, 3, 0, 0), 10, 25);
        var rule = TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(
            new DateTime(2026, 1, 1),
            new DateTime(2026, 12, 31),
            TimeSpan.FromMinutes(daylightMinutes),
            start,
            end);

        return TimeZoneInfo.CreateCustomTimeZone(
            "LiteralSeason",
            TimeSpan.FromMinutes(standardMinutes),
            "LiteralSeason",
            "Standard",
            "Daylight",
            [rule]);
    }

    /// <summary>Creates a three-tick raw UTC rule island with a signed one-tick offset.</summary>
    internal static TimeZoneInfo TickIsland(
        long start,
        long offset
    )
    {
        var marker0 = TimeZoneInfo.TransitionTime.CreateFixedDateRule(DateTime.MinValue, 1, 1);
        var marker1 = TimeZoneInfo.TransitionTime.CreateFixedDateRule(DateTime.MinValue.AddMilliseconds(1), 1, 1);
        var boundary = new DateTime(start, DateTimeKind.Utc);
        TimeZoneInfo.AdjustmentRule[] rules =
        [
            TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(
                DateTime.MinValue,
                boundary.AddTicks(-1),
                TimeSpan.Zero,
                marker0,
                marker1),
            TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(
                boundary,
                boundary.AddTicks(2),
                TimeSpan.Zero,
                marker0,
                marker1,
                TimeSpan.FromTicks(offset)),
            TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(
                boundary.AddTicks(3),
                DateTime.MaxValue.Date,
                TimeSpan.Zero,
                marker0,
                marker1),
        ];

        return TimeZoneInfo.CreateCustomTimeZone(
            "TickIsland",
            TimeSpan.Zero,
            "TickIsland",
            "Standard",
            "Daylight",
            rules);
    }

    /// <summary>Creates two exact raw UTC base-offset steps, without daylight transitions.</summary>
    internal static TimeZoneInfo Steps(
        long firstCut,
        long secondCut,
        long initialOffset,
        long middleOffset,
        long finalOffset
    )
    {
        var marker0 = TimeZoneInfo.TransitionTime.CreateFixedDateRule(DateTime.MinValue, 1, 1);
        var marker1 = TimeZoneInfo.TransitionTime.CreateFixedDateRule(DateTime.MinValue.AddMilliseconds(1), 1, 1);
        TimeZoneInfo.AdjustmentRule[] rules =
        [
            TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(
                DateTime.MinValue,
                new DateTime(firstCut - 1, DateTimeKind.Utc),
                TimeSpan.Zero,
                marker0,
                marker1,
                TimeSpan.FromTicks(initialOffset)),
            TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(
                new DateTime(firstCut, DateTimeKind.Utc),
                new DateTime(secondCut - 1, DateTimeKind.Utc),
                TimeSpan.Zero,
                marker0,
                marker1,
                TimeSpan.FromTicks(middleOffset)),
            TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(
                new DateTime(secondCut, DateTimeKind.Utc),
                DateTime.MaxValue.Date,
                TimeSpan.Zero,
                marker0,
                marker1,
                TimeSpan.FromTicks(finalOffset)),
        ];

        return TimeZoneInfo.CreateCustomTimeZone("Steps", TimeSpan.Zero, "Steps", "Standard", "Daylight", rules);
    }

    /// <summary>Copies a borrowed inline candidate owner into a test-only assertion value.</summary>
    internal static long[] Copy(
        CalendarClockCandidates candidates
    )
    {
        var values = new long[candidates.Count];

        for (var index = 0; index < values.Length; index++)
        {
            values[index] = candidates[index];
        }

        return values;
    }

    /// <summary>Creates a capacity-measured scope without a graph-transition budget.</summary>
    internal static GraphExecutionScope Scope(
        long capacity = 100000
    ) => new(
        new GraphQueryOptions
        {
            MaxRetainedSearchStates = capacity,
            MaxExaminedTransitions = 0,
        },
        timeProvider: null,
        observations: null,
        cancellationToken: TestContext.Current.CancellationToken);

    /// <summary>Defines one explicitly supplied UTC interval and its actual offset.</summary>
    internal readonly record struct OffsetInterval(
        long Start,
        long End,
        long Offset
    );
}
