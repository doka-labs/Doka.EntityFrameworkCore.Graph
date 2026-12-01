namespace Doka.Graph.Tests;

public sealed partial class CalendarZonePartitionTests
{
    private static TimeZoneInfo NormalizedYearZone(
        int year,
        bool includePrevious = false
    )
    {
        var start = TimeZoneInfo.TransitionTime.CreateFixedDateRule(DateTime.MinValue, 1, 1);
        var end = TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, 15, 0, 0), 2, 28);
        var rule = TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(
            new DateTime(year, 1, 1),
            new DateTime(year, 12, 31),
            TimeSpan.FromHours(1),
            start,
            end);

        var previousStart = TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, 2, 0, 0), 3, 1);
        var previousEnd = TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, 3, 0, 0), 10, 25);
        TimeZoneInfo.AdjustmentRule[] rules = includePrevious
            ? [AnnualRule(year - 1, previousStart, previousEnd), rule]
            : [rule];

        return TimeZoneInfo.CreateCustomTimeZone(
            "YearNormalization",
            TimeSpan.FromHours(2),
            "YearNormalization",
            "Standard",
            "Daylight",
            rules);
    }

    private static TimeZoneInfo MarkerZone(
        string scenario
    )
    {
        var marker0 = TimeZoneInfo.TransitionTime.CreateFixedDateRule(DateTime.MinValue, 1, 1);
        var marker1 = TimeZoneInfo.TransitionTime.CreateFixedDateRule(DateTime.MinValue.AddMilliseconds(1), 1, 1);
        var marchStart = TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, 2, 0, 0), 3, 1);
        var marchEnd = TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, 3, 0, 0), 3, 1);
        var octoberStart = TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, 2, 0, 0), 10, 1);
        var octoberEnd = TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, 3, 0, 0), 10, 25);
        TimeZoneInfo.AdjustmentRule[] rules = scenario switch
        {
            "SouthernPrevious" =>
            [
                AnnualRule(2023, octoberStart, marchEnd),
                AnnualRule(2024, marker0, marker1),
            ],
            "EndMarkerPrevious" =>
            [
                AnnualRule(2023, marchStart, marker1),
                AnnualRule(2024, marker0, octoberEnd),
            ],
            "NextBoth" =>
            [
                AnnualRule(2024, marchStart, marker1),
                AnnualRule(2025, marker0, marker1),
            ],
            "NextStart" =>
            [
                AnnualRule(2024, marchStart, marker1),
                AnnualRule(2025, marker0, marchEnd),
            ],
            "NextSouthern" =>
            [
                AnnualRule(2024, marchStart, marker1),
                AnnualRule(2025, octoberStart, marchEnd),
            ],
            "MissingNext" => [AnnualRule(2024, marchStart, marker1)],
            _ => throw new ArgumentOutOfRangeException(nameof(scenario)),
        };

        return TimeZoneInfo.CreateCustomTimeZone(
            "Markers",
            TimeSpan.FromHours(1),
            "Markers",
            "Standard",
            "Daylight",
            rules);
    }

    private static TimeZoneInfo.AdjustmentRule AnnualRule(
        int year,
        TimeZoneInfo.TransitionTime start,
        TimeZoneInfo.TransitionTime end
    ) => TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(
        new DateTime(year, 1, 1),
        new DateTime(year, 12, 31),
        TimeSpan.FromHours(1),
        start,
        end);

    private static CalendarReferenceOracle.OffsetInterval[] CoalesceSuccessful(
        CalendarZonePartition partition
    )
    {
        List<CalendarReferenceOracle.OffsetInterval> result = [];

        for (var index = 0; index < partition.Count; index++)
        {
            var cell = partition[index];
            GraphReadCleanup.Throw(cell.Fault);

            if (result.Count > 0
                && result[^1].Offset == cell.OffsetTicks
                && result[^1].End == cell.Start)
            {
                result[^1] = result[^1] with { End = cell.End };
            }
            else
            {
                result.Add(new CalendarReferenceOracle.OffsetInterval(cell.Start, cell.End, cell.OffsetTicks));
            }
        }

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        return result.ToArray();
    }

    private static (long Expected, long Actual)[] ObserveLiteralBoundaries(
        TimeZoneInfo zone,
        ReadOnlySpan<CalendarReferenceOracle.OffsetInterval> literal
    )
    {
        List<(long Expected, long Actual)> result = [];

        // WHY: Witnesses come only from the independent expected intervals, never production cells.
        foreach (var interval in literal)
        {
            long[] points =
            [
                interval.Start, interval.End - 1,
                interval.Start + (interval.End - interval.Start) / 2,
            ];

            // WHY: Observe the literal endpoint and midpoint witnesses directly, retaining their explicit order.
            // ReSharper disable once LoopCanBeConvertedToQuery
            foreach (var point in points)
            {
                result.Add(
                    (interval.Offset, zone.GetUtcOffset(new DateTime(point, DateTimeKind.Utc))
                        .Ticks));
            }
        }

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        return result.ToArray();
    }

    private static void AssertNativeWitnesses(
        ReadOnlySpan<(long Expected, long Actual)> witnesses
    )
    {
        for (var index = 0; index < witnesses.Length; index++)
        {
            Assert.Equal(witnesses[index].Expected, witnesses[index].Actual);
        }
    }

    private static CalendarReferenceOracle.OffsetInterval[] CopySuccessful(
        CalendarZonePartition partition
    )
    {
        var cells = new CalendarReferenceOracle.OffsetInterval[partition.Count];

        for (var index = 0; index < cells.Length; index++)
        {
            var cell = partition[index];
            GraphReadCleanup.Throw(cell.Fault);
            cells[index] = new CalendarReferenceOracle.OffsetInterval(cell.Start, cell.End, cell.OffsetTicks);
        }

        return cells;
    }
}
