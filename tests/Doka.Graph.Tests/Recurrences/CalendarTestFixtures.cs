namespace Doka.Graph.Tests;

/// <summary>Provides literal Gregorian dates and a declared one-hour 2026 clock change for calendar tests.</summary>
internal static class CalendarTestFixtures
{
    internal static DateTime Utc(
        int year,
        int month,
        int day,
        int hour = 0,
        int minute = 0,
        int second = 0
    )
        => new(
            year,
            month,
            day,
            hour,
            minute,
            second,
            DateTimeKind.Utc);

    internal static DateTime Local(
        int year,
        int month,
        int day,
        int hour = 0,
        int minute = 0
    )
        => new(
            year,
            month,
            day,
            hour,
            minute,
            0,
            DateTimeKind.Unspecified);

    internal static CalendarZoneSnapshot UtcZone() => new(TimeZoneInfo.Utc, 0, []);

    internal static GraphRecurrence.Calendar Raw() => new(
        new GraphCalendarPattern.Daily(1),
        "UTC",
        Utc(2026, 1, 1),
        Boundaries(9, 0, 10, 0),
        new GraphClockResolution(GraphClockGap.Error, GraphClockFold.Earlier),
        GraphGeneratedWindowPolicy.Error);

    internal static CalendarZoneSnapshot ClockZone(
        double daylightMinutes = 60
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

        var zone = TimeZoneInfo.CreateCustomTimeZone(
            "Calendar-fixture-" + daylightMinutes.ToString(CultureInfo.InvariantCulture),
            TimeSpan.FromHours(1),
            "Calendar fixture",
            "Standard",
            "Daylight",
            [rule]);

        return CalendarZonePreparation.Capture(zone);
    }

    internal static CalendarZoneSnapshot Forward28HourJump()
    {
        var start = TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1), 1, 1);
        var end = TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1), 12, 31);
        var before = TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(
            new DateTime(2026, 1, 1),
            new DateTime(2026, 3, 28),
            TimeSpan.Zero,
            start,
            end,
            TimeSpan.FromHours(-14));

        var after = TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(
            new DateTime(2026, 3, 29),
            new DateTime(2026, 12, 31),
            TimeSpan.Zero,
            start,
            end,
            TimeSpan.FromHours(14));

        return CalendarZonePreparation.Capture(
            TimeZoneInfo.CreateCustomTimeZone(
                "Calendar-28h-jump",
                TimeSpan.Zero,
                "Calendar 28h jump",
                "Calendar 28h jump",
                "Calendar 28h jump",
                [before, after]));
    }

    internal static PreparedCalendarRecurrence Prepare(
        CalendarZoneSnapshot zone,
        DateTime anchor,
        GraphCalendarWindow window,
        GraphCalendarPattern? pattern = null,
        GraphClockGap gap = GraphClockGap.Error,
        GraphClockFold fold = GraphClockFold.Earlier,
        GraphGeneratedWindowPolicy generated = GraphGeneratedWindowPolicy.Error,
        GraphRecurrenceBounds bounds = default
    ) => GraphRecurrencePreparation.Prepare(
        new GraphRecurrence.Calendar(
            pattern ?? new GraphCalendarPattern.Daily(1),
            zone.Id,
            anchor,
            window,
            new GraphClockResolution(gap, fold),
            generated,
            bounds),
        zone);

    internal static GraphTickRange Range(
        DateTime start,
        DateTime end
    ) => new(start.Ticks, end.Ticks);

    internal static async Task<(GraphTickRange[] Ranges, GraphRecurrenceCoverage Coverage, long? Retained)> DrainAsync(
        PreparedCalendarRecurrence rule,
        GraphTickRange coverage,
        GraphWindowSet? cuts,
        int batchSize,
        CancellationToken cancellationToken
    )
    {
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 4096 },
            timeProvider: default,
            observations: default,
            cancellationToken: cancellationToken);

        var cursor = rule.Open(
            coverage,
            execution,
            cuts is null
                ? null
                : new GraphWindowSetExceptionSource(cuts, 1));

        GraphTickRange[] result;

        try
        {
            result = await GraphRecurrenceTestFixtures.CollectAsync(
                cursor,
                batchSize,
                cancellationToken: cancellationToken);
        }
        finally
        {
            await cursor.DisposeAsync();
        }

        return (result, cursor.Coverage, execution.RetainedRecords);
    }

    internal static GraphTickRange[] Compose(
        PreparedCalendarRecurrence rule,
        DateTime localDate,
        GraphExecutionScope? execution = null
    )
    {
        execution ??= new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 4096 },
            timeProvider: default,
            observations: default,
            cancellationToken: TestContext.Current.CancellationToken);

        using var resolver = new CalendarClockResolver(rule.Zone, execution);
        var selected = CalendarWindowComposer.Compose(
            rule,
            localDate,
            resolver,
            execution,
            TestContext.Current.CancellationToken);

        var result = new GraphTickRange[selected.Count];

        try
        {
            for (var index = 0; index < result.Length; index++)
            {
                result[index] = new GraphTickRange((long)selected.StartAt(index), (long)selected.EndAt(index));
            }
        }
        finally
        {
            GraphReadCleanup.Throw(selected.Release());
        }

        return result;
    }

    internal static GraphCalendarWindow.LocalBoundaries Boundaries(
        int startHour,
        int startMinute,
        int endHour,
        int endMinute,
        int dayOffset = 0,
        GraphBoundaryPairing? pairing = null
    )
        => new(new TimeSpan(startHour, startMinute, 0), new TimeSpan(endHour, endMinute, 0), dayOffset, pairing);
}
