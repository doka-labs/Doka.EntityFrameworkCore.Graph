namespace Doka.Graph.Tests;

public sealed partial class CalendarCountTests
{
    [Theory]
    [InlineData("RC001", GraphMissingDay.Skip, 3, 5, 31)]
    [InlineData("RC002", GraphMissingDay.LastDay, 2, 3, 31)]
    public async Task DrainAsync_Count_ConsumesOnlyValidOriginalMonthlyPositions(
        string caseId,
        GraphMissingDay missing,
        int middleMonth,
        int lastMonth,
        int lastDay
    )
    {
        // Arrange
        var rule = Monthly(missing);
        var request = CalendarTestFixtures.Range(
            CalendarTestFixtures.Utc(2026, 1, 1),
            CalendarTestFixtures.Utc(2026, 8, 1));

        // Act
        var result = await CalendarTestFixtures.DrainAsync(
            rule,
            request,
            cuts: null,
            batchSize: 1,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.NotEmpty(caseId);
        Assert.Equal(3, result.Ranges.Length);
        Assert.Equal(
            CalendarTestFixtures.Utc(2026, 1, 31, 9)
                .Ticks,
            result.Ranges[0].StartInclusive);

        Assert.Equal(
            CalendarTestFixtures.Utc(
                    2026,
                    middleMonth,
                    missing is GraphMissingDay.Skip
                        ? 31
                        : 28,
                    9)
                .Ticks,
            result.Ranges[1].StartInclusive);

        Assert.Equal(
            CalendarTestFixtures.Utc(2026, lastMonth, lastDay, 9)
                .Ticks,
            result.Ranges[2].StartInclusive);

        Assert.Equal(0, result.Retained);
    }

    [Fact]
    public async Task DrainAsync_Rc003RemovingMarch_DoesNotRefillWithJuly()
    {
        // Arrange
        var rule = Monthly(GraphMissingDay.Skip);
        var cuts = GraphWindowSet.Create(
        [
            new GraphTimeWindow(
                CalendarTestFixtures.Utc(2026, 3, 31, 9),
                CalendarTestFixtures.Utc(2026, 3, 31, 10)),
        ]);

        // Act
        var result = await CalendarTestFixtures.DrainAsync(
            rule,
            CalendarTestFixtures.Range(
                CalendarTestFixtures.Utc(2026, 1, 1),
                CalendarTestFixtures.Utc(2026, 8, 1)),
            cuts,
            batchSize: 1,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(
            new[]
            {
                CalendarTestFixtures.Range(
                    CalendarTestFixtures.Utc(2026, 1, 31, 9),
                    CalendarTestFixtures.Utc(2026, 1, 31, 10)),
                CalendarTestFixtures.Range(
                    CalendarTestFixtures.Utc(2026, 5, 31, 9),
                    CalendarTestFixtures.Utc(2026, 5, 31, 10)),
            },
            result.Ranges);
    }

    [Fact]
    public async Task DrainAsync_RC004TwoExceptionFragments_StillConsumeOneOccurrence()
    {
        // Arrange
        var rule = CalendarTestFixtures.Prepare(
            CalendarTestFixtures.UtcZone(),
            CalendarTestFixtures.Utc(2026, 1, 1),
            CalendarTestFixtures.Boundaries(9, 0, 12, 0),
            bounds: new GraphRecurrenceBounds(1, null, null));

        var cuts = GraphWindowSet.Create(
        [
            new GraphTimeWindow(
                CalendarTestFixtures.Utc(2026, 1, 1, 10),
                CalendarTestFixtures.Utc(2026, 1, 1, 11)),
        ]);

        // Act
        var result = await CalendarTestFixtures.DrainAsync(
            rule,
            CalendarTestFixtures.Range(
                CalendarTestFixtures.Utc(2026, 1, 1),
                CalendarTestFixtures.Utc(2026, 1, 3)),
            cuts,
            batchSize: 1,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(
            new[]
            {
                CalendarTestFixtures.Range(
                    CalendarTestFixtures.Utc(2026, 1, 1, 9),
                    CalendarTestFixtures.Utc(2026, 1, 1, 10)),
                CalendarTestFixtures.Range(
                    CalendarTestFixtures.Utc(2026, 1, 1, 11),
                    CalendarTestFixtures.Utc(2026, 1, 1, 12)),
            },
            result.Ranges);
    }

    [Fact]
    public async Task DrainAsync_Rc005BothFoldWindows_BelongToTheSameLogicalCountUnit()
    {
        // Arrange
        var midnight = CalendarTestFixtures.Utc(2026, 10, 25);
        var rule = CalendarTestFixtures.Prepare(
            CalendarTestFixtures.ClockZone(),
            midnight,
            CalendarTestFixtures.Boundaries(2, 15, 2, 45, pairing: GraphBoundaryPairing.Corresponding),
            fold: GraphClockFold.Both,
            bounds: new GraphRecurrenceBounds(1, null, null));

        // Act
        var result = await CalendarTestFixtures.DrainAsync(
            rule,
            CalendarTestFixtures.Range(midnight, midnight.AddDays(3)),
            cuts: null,
            batchSize: 1,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(
            new[]
            {
                CalendarTestFixtures.Range(midnight.AddMinutes(15), midnight.AddMinutes(45)),
                CalendarTestFixtures.Range(midnight.AddMinutes(75), midnight.AddMinutes(105)),
            },
            result.Ranges);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task DrainAsync_RC006MixedPositiveAndOmittedPartners_ConsumeOneSourceCountUnit(
        long count
    )
    {
        // Arrange
        var day = CalendarTestFixtures.Utc(2026, 7, 1);
        var rule = CalendarTestFixtures.Prepare(
            MixedPartnerZone(day),
            day,
            new GraphCalendarWindow.LocalBoundaries(
                TimeSpan.FromTicks(100),
                TimeSpan.FromTicks(110),
                0,
                GraphBoundaryPairing.Corresponding),
            fold: GraphClockFold.Both,
            generated: GraphGeneratedWindowPolicy.SkipOccurrence,
            bounds: new GraphRecurrenceBounds(count, null, null));

        var expected = count == 1
            ? new[] { new GraphTickRange(day.Ticks + 10, day.Ticks + 20) }
            : new[]
            {
                new GraphTickRange(day.Ticks + 10, day.Ticks + 20),
                new GraphTickRange(
                    day.AddDays(1)
                        .Ticks,
                    day.AddDays(1)
                        .Ticks
                    + 10),
            };

        // Act
        var result = await CalendarTestFixtures.DrainAsync(
            rule,
            CalendarTestFixtures.Range(day, day.AddDays(3)),
            cuts: null,
            batchSize: 1,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(expected, result.Ranges);
        Assert.True(result.Coverage.IsComplete);
        Assert.Equal(0, result.Retained);
    }

    [Fact]
    public async Task DrainAsync_Rc007FirstEntirelyOmittedPosition_DoesNotConsumeCount()
    {
        // Arrange
        var rule = CalendarTestFixtures.Prepare(
            CalendarTestFixtures.ClockZone(),
            CalendarTestFixtures.Utc(2026, 3, 29),
            CalendarTestFixtures.Boundaries(2, 10, 2, 40),
            gap: GraphClockGap.FirstValidAfter,
            generated: GraphGeneratedWindowPolicy.SkipOccurrence,
            bounds: new GraphRecurrenceBounds(1, null, null));

        // Act
        var result = await CalendarTestFixtures.DrainAsync(
            rule,
            CalendarTestFixtures.Range(CalendarTestFixtures.Utc(2026, 3, 29), CalendarTestFixtures.Utc(2026, 4, 2)),
            cuts: null,
            batchSize: 1,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(
            CalendarTestFixtures.Range(
                CalendarTestFixtures.Utc(2026, 3, 30, 0, 10),
                CalendarTestFixtures.Utc(2026, 3, 30, 0, 40)),
            Assert.Single(result.Ranges));
    }

    [Fact]
    public async Task DrainAsync_Rc009_UnionHappensAfterTheTwoUtcOccurrencesAreSelected()
    {
        // Arrange
        var rule = GraphRecurrencePreparation.Prepare(
            new GraphRecurrence.UtcPeriodic(
                new GraphTimeWindow(CalendarTestFixtures.Utc(2026, 1, 1, 9), CalendarTestFixtures.Utc(2026, 1, 1, 11)),
                TimeSpan.FromHours(1),
                new GraphRecurrenceBounds(2, null, null)));

        // Act
        var result = await GraphRecurrenceTestFixtures.DrainAsync(
            rule,
            CalendarTestFixtures.Range(CalendarTestFixtures.Utc(2026, 1, 1), CalendarTestFixtures.Utc(2026, 1, 3)),
            cuts: null,
            batchSize: 2,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(
            CalendarTestFixtures.Range(
                CalendarTestFixtures.Utc(2026, 1, 1, 9),
                CalendarTestFixtures.Utc(2026, 1, 1, 12)),
            Assert.Single(result.Ranges));
    }

    [Fact]
    public async Task DrainAsync_Rc010DistinctOriginalDatesCountTwiceBeforeTheirIdenticalUtcWindows_AreUnited()
    {
        // Arrange
        var zone = CalendarTestFixtures.Forward28HourJump();
        var rule = CalendarTestFixtures.Prepare(
            zone,
            CalendarTestFixtures.Utc(2026, 3, 28, 14),
            new GraphCalendarWindow.StartWithDuration(TimeSpan.FromHours(12), TimeSpan.FromHours(1)),
            gap: GraphClockGap.FirstValidAfter,
            bounds: new GraphRecurrenceBounds(2, null, null));

        // Act
        var result = await CalendarTestFixtures.DrainAsync(
            rule,
            CalendarTestFixtures.Range(CalendarTestFixtures.Utc(2026, 3, 28), CalendarTestFixtures.Utc(2026, 4, 2)),
            cuts: null,
            batchSize: 1,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(
            CalendarTestFixtures.Range(
                CalendarTestFixtures.Utc(2026, 3, 29),
                CalendarTestFixtures.Utc(2026, 3, 29, 1)),
            Assert.Single(result.Ranges));
    }

    [Theory]
    [InlineData(5, 1)]
    [InlineData(7, 0)]
    public async Task DrainAsync_Rc011_CountStartsAtTheRuleAnchorForEveryIndependentQuery(
        int month,
        int expected
    )
    {
        // Arrange
        var rule = Monthly(GraphMissingDay.Skip);

        // Act
        var result = await CalendarTestFixtures.DrainAsync(
            rule,
            CalendarTestFixtures.Range(
                CalendarTestFixtures.Utc(2026, month, 1),
                CalendarTestFixtures
                    .Utc(2026, month, 1)
                    .AddMonths(1)),
            cuts: null,
            batchSize: 1,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(expected, result.Ranges.Length);
        Assert.True(result.Coverage.IsComplete);
    }

    [Fact]
    public async Task DrainAsync_Rc012UtcCountAlso_DoesNotRefillAnExcludedSecondDay()
    {
        // Arrange
        var rule = GraphRecurrencePreparation.Prepare(
            new GraphRecurrence.UtcPeriodic(
                new GraphTimeWindow(CalendarTestFixtures.Utc(2026, 1, 1, 9), CalendarTestFixtures.Utc(2026, 1, 1, 10)),
                TimeSpan.FromDays(1),
                new GraphRecurrenceBounds(3, null, null)));

        var cuts = GraphWindowSet.Create(
        [
            new GraphTimeWindow(
                CalendarTestFixtures.Utc(2026, 1, 2),
                CalendarTestFixtures.Utc(2026, 1, 3)),
        ]);

        // Act
        var result = await GraphRecurrenceTestFixtures.DrainAsync(
            rule,
            CalendarTestFixtures.Range(
                CalendarTestFixtures.Utc(2026, 1, 1),
                CalendarTestFixtures.Utc(2026, 1, 5)),
            cuts,
            batchSize: 2,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(2, result.Ranges.Length);
        Assert.Equal(
            CalendarTestFixtures.Utc(2026, 1, 3, 9)
                .Ticks,
            result.Ranges[1].StartInclusive);
    }

    [Fact]
    public async Task DrainAsync_Rc014Finite_EmptyCoverageDoesNotSearchUnneededFutureToFillCount()
    {
        // Arrange
        var rule = CalendarTestFixtures.Prepare(
            CalendarTestFixtures.UtcZone(),
            CalendarTestFixtures.Utc(2026, 2, 1),
            CalendarTestFixtures.Boundaries(9, 0, 10, 0),
            new GraphCalendarPattern.Monthly(1, 31, GraphMissingDay.Skip),
            bounds: new GraphRecurrenceBounds(3, null, null));

        // Act
        var result = await CalendarTestFixtures.DrainAsync(
            rule,
            CalendarTestFixtures.Range(CalendarTestFixtures.Utc(2026, 2, 1), CalendarTestFixtures.Utc(2026, 3, 1)),
            cuts: null,
            batchSize: 1,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Empty(result.Ranges);
        Assert.True(result.Coverage.IsComplete);
    }

    [Fact]
    public async Task DrainAsync_Rc016CountExhaustion_DoesNotInspectALaterMissingDayError()
    {
        // Arrange
        var rule = CalendarTestFixtures.Prepare(
            CalendarTestFixtures.UtcZone(),
            CalendarTestFixtures.Utc(2026, 1, 1),
            CalendarTestFixtures.Boundaries(9, 0, 10, 0),
            new GraphCalendarPattern.Monthly(1, 31, GraphMissingDay.Error),
            bounds: new GraphRecurrenceBounds(1, null, null));

        // Act
        var result = await CalendarTestFixtures.DrainAsync(
            rule,
            CalendarTestFixtures.Range(CalendarTestFixtures.Utc(2026, 1, 1), CalendarTestFixtures.Utc(2026, 4, 1)),
            cuts: null,
            batchSize: 1,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(
            CalendarTestFixtures.Utc(2026, 1, 31, 9)
                .Ticks,
            Assert.Single(result.Ranges)
                .StartInclusive);

        Assert.True(result.Coverage.IsComplete);
    }
}
