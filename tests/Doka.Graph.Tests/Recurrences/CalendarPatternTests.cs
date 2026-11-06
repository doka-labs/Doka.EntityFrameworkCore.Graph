namespace Doka.Graph.Tests;

public sealed class CalendarPatternTests
{
    [Theory]
    [InlineData(GraphMissingDay.Skip, 0)]
    [InlineData(GraphMissingDay.LastDay, 28)]
    [InlineData(GraphMissingDay.Error, -1)]
    public void MD001MD002MD003FebruaryMissingDayHasOnlyTheExplicitResponse(
        GraphMissingDay policy,
        int expectedDay
    )
    {
        // Arrange
        var rule = Rule(new GraphCalendarPattern.Monthly(1, 31, policy), CalendarTestFixtures.Utc(2026, 2, 1));
        var cursor = new CalendarPatternCursor(rule, 0);

        // Act
        DateTime? actual = null;
        var failure = Record.Exception(() => cursor.TryReadDate(out actual));

        // Assert
        if (expectedDay < 0)
        {
            Assert.Equal(
                GraphRecurrenceFailureReason.MissingCalendarDay,
                Assert.IsType<GraphRecurrenceException>(failure)
                    .Reason);
        }
        else
        {
            Assert.Null(failure);
            Assert.Equal(
                expectedDay == 0
                    ? null
                    : CalendarTestFixtures.Local(2026, 2, expectedDay),
                actual);
        }
    }

    [Fact]
    public void MD004MonthEndReplacementKeepsOriginalDay()
    {
        // Arrange
        var cursor = new CalendarPatternCursor(
            Rule(
                new GraphCalendarPattern.Monthly(1, 31, GraphMissingDay.LastDay),
                CalendarTestFixtures.Utc(2026, 1, 1)),
            0);

        // Act
        var dates = Read(cursor, 4);

        // Assert
        Assert.Equal(
            new DateTime?[]
            {
                CalendarTestFixtures.Local(2026, 1, 31),
                CalendarTestFixtures.Local(2026, 2, 28),
                CalendarTestFixtures.Local(2026, 3, 31),
                CalendarTestFixtures.Local(2026, 4, 30),
            },
            dates);
    }

    [Fact]
    public void MD005LeapFebruaryUsesItsActualLastDay()
    {
        // Arrange
        var cursor = new CalendarPatternCursor(
            Rule(
                new GraphCalendarPattern.Monthly(1, 31, GraphMissingDay.LastDay),
                CalendarTestFixtures.Utc(2024, 2, 1)),
            0);

        // Act
        var dates = Read(cursor, 1);

        // Assert
        Assert.Equal(CalendarTestFixtures.Local(2024, 2, 29), Assert.Single(dates));
    }

    [Theory]
    [InlineData(GraphMissingDay.Skip)]
    [InlineData(GraphMissingDay.LastDay)]
    [InlineData(GraphMissingDay.Error)]
    public void MD006ExistingDayIsNeverReplaced(
        GraphMissingDay policy
    )
    {
        // Arrange
        var cursor = new CalendarPatternCursor(
            Rule(
                new GraphCalendarPattern.Monthly(1, 15, policy),
                CalendarTestFixtures.Utc(2026, 2, 1)),
            0);

        // Act
        var dates = Read(cursor, 1);

        // Assert
        Assert.Equal(CalendarTestFixtures.Local(2026, 2, 15), Assert.Single(dates));
    }

    [Theory]
    [InlineData(GraphMissingDay.Skip, 0)]
    [InlineData(GraphMissingDay.LastDay, 28)]
    [InlineData(GraphMissingDay.Error, -1)]
    public void MD007YearlyLeapDayUsesTheSameMissingDayAuthority(
        GraphMissingDay policy,
        int expectedDay
    )
    {
        // Arrange
        var cursor = new CalendarPatternCursor(
            Rule(
                new GraphCalendarPattern.Yearly(1, 2, 29, policy),
                CalendarTestFixtures.Utc(2025, 1, 1)),
            0);

        // Act
        DateTime? actual = null;
        var failure = Record.Exception(() => cursor.TryReadDate(out actual));

        // Assert
        if (expectedDay < 0)
        {
            Assert.Equal(
                GraphRecurrenceFailureReason.MissingCalendarDay,
                Assert.IsType<GraphRecurrenceException>(failure)
                    .Reason);
        }
        else
        {
            Assert.Null(failure);
            Assert.Equal(
                expectedDay == 0
                    ? null
                    : CalendarTestFixtures.Local(2025, 2, expectedDay),
                actual);
        }
    }

    [Fact]
    public void MD008YearlyReplacementReturnsToLeapDay()
    {
        // Arrange
        var cursor = new CalendarPatternCursor(
            Rule(
                new GraphCalendarPattern.Yearly(1, 2, 29, GraphMissingDay.LastDay),
                CalendarTestFixtures.Utc(2024, 1, 1)),
            0);

        // Act
        var dates = Read(cursor, 5);

        // Assert
        Assert.Equal(CalendarTestFixtures.Local(2024, 2, 29), dates[0]);
        Assert.Equal(CalendarTestFixtures.Local(2025, 2, 28), dates[1]);
        Assert.Equal(CalendarTestFixtures.Local(2028, 2, 29), dates[4]);
    }

    [Fact]
    public void MD009OmittedMonthDoesNotMoveThePhase()
    {
        // Arrange
        var cursor = new CalendarPatternCursor(
            Rule(
                new GraphCalendarPattern.Monthly(1, 31, GraphMissingDay.Skip),
                CalendarTestFixtures.Utc(2026, 1, 1)),
            0);

        // Act
        var dates = Read(cursor, 3);

        // Assert
        Assert.Equal(
            new DateTime?[] { CalendarTestFixtures.Local(2026, 1, 31), null, CalendarTestFixtures.Local(2026, 3, 31) },
            dates);
    }

    [Theory]
    [InlineData(0, 1, 1)]
    [InlineData(32, 1, 1)]
    [InlineData(1, 0, 1)]
    [InlineData(1, 13, 1)]
    [InlineData(1, 1, 0)]
    [InlineData(1, 1, -1)]
    public void MD010InvalidDayMonthOrIntervalIsAConfigurationError(
        int day,
        int month,
        int interval
    )
    {
        // Arrange
        var pattern = new GraphCalendarPattern.Yearly(interval, month, day, GraphMissingDay.Skip);

        // Act
        var failure = Record.Exception(() => Rule(pattern, CalendarTestFixtures.Utc(2026, 1, 1)));

        // Assert
        Assert.Equal(
            GraphRecurrenceFailureReason.InvalidCalendarPattern,
            Assert.IsType<GraphRecurrenceException>(failure)
                .Reason);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    [InlineData(9)]
    [InlineData(10)]
    [InlineData(11)]
    [InlineData(12)]
    [InlineData(13)]
    [InlineData(14)]
    public void EveryMalformedPatternFamilyHasTheExactDefinitionFailure(
        int form
    )
    {
        // Arrange
        GraphCalendarPattern pattern = form switch
        {
            0 => new GraphCalendarPattern.Daily(0),
            1 => new GraphCalendarPattern.Daily(-1),
            2 => new GraphCalendarPattern.Weekly(0, DayOfWeek.Monday),
            3 => new GraphCalendarPattern.Weekly(-1, DayOfWeek.Monday),
            4 => new GraphCalendarPattern.Weekly(1, (DayOfWeek)(-1)),
            5 => new GraphCalendarPattern.Weekly(1, (DayOfWeek)7),
            6 => new GraphCalendarPattern.Monthly(0, 1, GraphMissingDay.Skip),
            7 => new GraphCalendarPattern.Monthly(-1, 1, GraphMissingDay.Skip),
            8 => new GraphCalendarPattern.Monthly(1, 0, GraphMissingDay.Skip),
            9 => new GraphCalendarPattern.Monthly(1, 32, GraphMissingDay.Skip),
            10 => new GraphCalendarPattern.Monthly(1, 31, GraphMissingDay.Unspecified),
            11 => new GraphCalendarPattern.Monthly(1, 31, (GraphMissingDay)99),
            12 => new GraphCalendarPattern.Yearly(1, 2, 29, GraphMissingDay.Unspecified),
            13 => new GraphCalendarPattern.Yearly(1, 2, 29, (GraphMissingDay)99),
            _ => new UnknownPattern(),
        };

        var raw = CalendarTestFixtures.Raw() with { Pattern = pattern };

        // Act
        var failure = Record.Exception(() => GraphRecurrencePreparation.Prepare(raw, CalendarTestFixtures.UtcZone()));

        // Assert
        Assert.Equal(
            GraphRecurrenceFailureReason.InvalidCalendarPattern,
            Assert.IsType<GraphRecurrenceException>(failure)
                .Reason);
    }

    [Fact]
    public void DailyWeeklyAndOriginalMonthIntervalsHaveLiteralPhases()
    {
        // Arrange
        var anchor = CalendarTestFixtures.Utc(2026, 1, 7, 18);
        var daily = new CalendarPatternCursor(Rule(new GraphCalendarPattern.Daily(2), anchor), 0);
        var weekly = new CalendarPatternCursor(Rule(new GraphCalendarPattern.Weekly(2, DayOfWeek.Monday), anchor), 0);
        var monthly = new CalendarPatternCursor(
            Rule(
                new GraphCalendarPattern.Monthly(2, 31, GraphMissingDay.LastDay),
                anchor),
            0);

        // Act
        var days = Read(daily, 3);
        var weeks = Read(weekly, 3);
        var months = Read(monthly, 3);

        // Assert
        Assert.Equal(
            new DateTime?[]
            {
                CalendarTestFixtures.Local(2026, 1, 7),
                CalendarTestFixtures.Local(2026, 1, 9),
                CalendarTestFixtures.Local(2026, 1, 11),
            },
            days);

        Assert.Equal(
            new DateTime?[]
            {
                CalendarTestFixtures.Local(2026, 1, 12),
                CalendarTestFixtures.Local(2026, 1, 26),
                CalendarTestFixtures.Local(2026, 2, 9),
            },
            weeks);

        Assert.Equal(
            new DateTime?[]
            {
                CalendarTestFixtures.Local(2026, 1, 31),
                CalendarTestFixtures.Local(2026, 3, 31),
                CalendarTestFixtures.Local(2026, 5, 31),
            },
            months);
    }

    [Fact]
    public async Task AnchorUsesLocalDateAndAllowsAnEarlierSameDateClock()
    {
        // Arrange
        var rule = Rule(new GraphCalendarPattern.Daily(1), CalendarTestFixtures.Utc(2026, 1, 1, 18));

        // Act
        var result = await CalendarTestFixtures.DrainAsync(
            rule,
            CalendarTestFixtures.Range(CalendarTestFixtures.Utc(2026, 1, 1), CalendarTestFixtures.Utc(2026, 1, 2)),
            cuts: null,
            batchSize: 1,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(
            CalendarTestFixtures.Range(
                CalendarTestFixtures.Utc(2026, 1, 1, 9),
                CalendarTestFixtures.Utc(2026, 1, 1, 10)),
            Assert.Single(result.Ranges));
    }

    [Fact]
    public async Task OffsetAnchorUsesTheActualLocalDateRatherThanTheUtcDate()
    {
        // Arrange
        var zone = TimeZoneInfo.CreateCustomTimeZone(
            "Calendar-fixed-plus2",
            TimeSpan.FromHours(2),
            "Calendar fixed plus2",
            "Calendar fixed plus2");

        var snapshot = new CalendarZoneSnapshot(
            zone,
            TimeSpan.FromHours(2)
                .Ticks,
            []);

        var rule = CalendarTestFixtures.Prepare(
            snapshot,
            CalendarTestFixtures.Utc(2026, 1, 1, 23, 30),
            CalendarTestFixtures.Boundaries(9, 0, 10, 0),
            bounds: new GraphRecurrenceBounds(1, null, null));

        // Act
        var result = await CalendarTestFixtures.DrainAsync(
            rule,
            CalendarTestFixtures.Range(CalendarTestFixtures.Utc(2026, 1, 1), CalendarTestFixtures.Utc(2026, 1, 3)),
            cuts: null,
            batchSize: 1,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(CalendarTestFixtures.Local(2026, 1, 2), rule.AnchorLocalDate);
        Assert.Equal(
            CalendarTestFixtures.Range(
                CalendarTestFixtures.Utc(2026, 1, 2, 7),
                CalendarTestFixtures.Utc(2026, 1, 2, 8)),
            Assert.Single(result.Ranges));
    }

    [Fact]
    public void PreAnchorYearlyDateDoesNotEvaluateItsMissingDayError()
    {
        // Arrange
        var cursor = new CalendarPatternCursor(
            Rule(
                new GraphCalendarPattern.Yearly(1, 2, 29, GraphMissingDay.Error),
                CalendarTestFixtures.Utc(2025, 3, 1)),
            0);

        // Act
        var dates = Read(cursor, 1);

        // Assert
        Assert.Null(Assert.Single(dates));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NativeLowercaseUtcLookupBindsTheResolvedCanonicalIdentity(
        bool suppliedSnapshot
    )
    {
        // Arrange
        var raw = new GraphRecurrence.Calendar(
            new GraphCalendarPattern.Daily(1),
            "utc",
            CalendarTestFixtures.Utc(2026, 1, 1),
            CalendarTestFixtures.Boundaries(9, 0, 10, 0),
            new GraphClockResolution(GraphClockGap.Error, GraphClockFold.Earlier),
            GraphGeneratedWindowPolicy.Error);

        // Act
        var prepared = suppliedSnapshot
            ? CalendarRecurrencePreparation.Prepare(raw, CalendarTestFixtures.UtcZone())
            : CalendarRecurrencePreparation.Prepare(raw);

        // Assert
        Assert.Equal("UTC", prepared.Zone.Id);
        Assert.Equal(CalendarTestFixtures.Local(2026, 1, 1), prepared.AnchorLocalDate);
    }

    [Fact]
    public void ExplicitDifferentSnapshotCannotMasqueradeAsTheDeclaredZone()
    {
        // Arrange
        var raw = new GraphRecurrence.Calendar(
            new GraphCalendarPattern.Daily(1),
            "Calendar-other-zone",
            CalendarTestFixtures.Utc(2026, 1, 1),
            CalendarTestFixtures.Boundaries(9, 0, 10, 0),
            new GraphClockResolution(GraphClockGap.Error, GraphClockFold.Earlier),
            GraphGeneratedWindowPolicy.Error);

        // Act
        var failure = Record.Exception(() => GraphRecurrencePreparation.Prepare(raw, CalendarTestFixtures.UtcZone()));

        // Assert
        Assert.Equal(
            GraphRecurrenceFailureReason.UnsupportedClockMap,
            Assert.IsType<GraphRecurrenceException>(failure)
                .Reason);
    }

    private static PreparedCalendarRecurrence Rule(
        GraphCalendarPattern pattern,
        DateTime anchor
    )
        => CalendarTestFixtures.Prepare(
            CalendarTestFixtures.UtcZone(),
            anchor,
            CalendarTestFixtures.Boundaries(9, 0, 10, 0),
            pattern,
            bounds: new GraphRecurrenceBounds(10, null, null));

    private static DateTime?[] Read(
        CalendarPatternCursor cursor,
        int count
    )
    {
        var result = new DateTime?[count];

        for (var index = 0; index < count; index++)
        {
            if (!cursor.TryReadDate(out result[index]))
            {
                throw new InvalidOperationException("The literal fixture unexpectedly exhausted the local axis.");
            }
        }

        return result;
    }

    private sealed record UnknownPattern : GraphCalendarPattern;
}
