namespace Doka.Graph.Tests;

/// <summary>Provides host-owned collection and independent finite tick expectations for recurrence tests.</summary>
internal static class GraphRecurrenceTestFixtures
{
    internal static DateTime Utc(
        long ticks
    ) => new(ticks, DateTimeKind.Utc);

    internal static GraphRecurrence.UtcPeriodic Rule(
        long? start,
        long? end,
        long period,
        long? count = null,
        long? lastStart = null,
        long? hardEnd = null
    ) => new(
        new GraphTimeWindow(
            start is { } first
                ? Utc(first)
                : null,
            end is { } last
                ? Utc(last)
                : null),
        TimeSpan.FromTicks(period),
        new GraphRecurrenceBounds(
            count,
            lastStart is { } bound
                ? Utc(bound)
                : null,
            hardEnd is { } limit
                ? Utc(limit)
                : null));

    internal static GraphWindowSet Cuts(
        params long[] endpoints
    )
    {
        var windows = new GraphTimeWindow[endpoints.Length / 2];

        for (var index = 0; index < windows.Length; index++)
        {
            windows[index] = new GraphTimeWindow(Utc(endpoints[index * 2]), Utc(endpoints[index * 2 + 1]));
        }

        return GraphWindowSet.Create(windows);
    }

    internal static async Task<(GraphTickRange[] Ranges, GraphRecurrenceCoverage Coverage, long? Retained)> DrainAsync(
        PreparedGraphRecurrence rule,
        GraphTickRange coverage,
        GraphWindowSet? cuts,
        int batchSize,
        CancellationToken cancellationToken
    )
    {
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 128 },
            timeProvider: null,
            observations: null,
            cancellationToken: cancellationToken);

        var cursor = rule.Open(
            coverage,
            execution,
            cuts is null
                ? null
                : new GraphWindowSetExceptionSource(cuts, 1));

        List<GraphTickRange> ranges = [];

        try
        {
            while (await cursor.ReadNextAsync(batchSize, cancellationToken) is { } batch)
            {
                using (batch)
                {
                    for (var index = 0; index < batch.Count; index++)
                    {
                        ranges.Add(batch[index]);
                    }
                }
            }
        }
        finally
        {
            await cursor.DisposeAsync();
        }

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        return (ranges.ToArray(), cursor.Coverage, execution.RetainedRecords);
    }

    internal static bool[] Points(
        IReadOnlyList<GraphTickRange> ranges,
        int count
    )
    {
        var result = new bool[count];

        for (var point = 0; point < count; point++)
        {
            // WHY: Scan the indexed range result for each literal point without changing the source representation.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < ranges.Count; index++)
            {
                result[point] |= ranges[index].StartInclusive <= point && point < ranges[index].EndExclusive;
            }
        }

        return result;
    }

    internal static bool[] ExplicitOracle(
        int start,
        int width,
        int period,
        int count,
        int lastStart,
        int hardEnd,
        GraphWindowSet? cuts = null,
        int pointCount = 12
    )
    {
        var result = new bool[pointCount];

        // WHY: Small explicit occurrence/tick enumeration is independent of the production index,
        // floor-division, analytic-union and exclusion-skip algorithms.
        for (var occurrence = 0; occurrence < count; occurrence++)
        {
            var first = start + occurrence * period;
            var end = first + width;

            for (var point = 0; point < pointCount; point++)
            {
                if ((lastStart >= 0 && first > lastStart)
                    || (hardEnd >= 0 && point >= hardEnd))
                {
                    continue;
                }

                if (first <= point
                    && point < end
                    && (cuts is null || !cuts.Contains(Utc(point))))
                {
                    result[point] = true;
                }
            }
        }

        return result;
    }

    internal static async Task<GraphTickRange[]> CollectAsync(
        GraphRecurrenceCursor cursor,
        int batchSize,
        CancellationToken cancellationToken
    )
    {
        List<GraphTickRange> result = [];

        while (await cursor.ReadNextAsync(batchSize, cancellationToken) is { } batch)
        {
            using (batch)
            {
                for (var index = 0; index < batch.Count; index++)
                {
                    result.Add(batch[index]);
                }
            }
        }

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        return result.ToArray();
    }

    internal sealed class ManualClock : TimeProvider
    {
        internal long Ticks { get; set; }
        internal int Reads { get; private set; }

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp()
        {
            Reads++;

            return Ticks;
        }
    }
}
