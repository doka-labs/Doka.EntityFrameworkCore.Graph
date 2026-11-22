namespace Doka.Graph.Tests;

public sealed class CalendarCountTests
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
    [InlineData("SelectedOmission", GraphGeneratedWindowPolicy.SkipOccurrence)]
    [InlineData("SelectedFailure", GraphGeneratedWindowPolicy.Error)]
    public void AddBoundaries_EverySelectedPartner_IsValidatedBeforeALogicalOccurrenceCanBeCounted(
        string caseId,
        GraphGeneratedWindowPolicy policy
    )
    {
        // Arrange
        var scope = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 8 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var starts = CalendarClockCandidates.Create(scope, 15, 75);
        var ends = CalendarClockCandidates.Create(scope, 45, 60);
        var selected = new CalendarResolvedOccurrence(scope);
        Exception? failure = null;

        // Act
        try
        {
            CalendarWindowComposer.AddBoundaries(
                ref selected,
                ref starts,
                ref ends,
                GraphBoundaryPairing.Corresponding,
                policy);
        }
        catch (Exception error)
        {
            failure = error;
        }

        var validLogicalPositions = failure is null && selected.Count > 0
            ? 1
            : 0;

        GraphReadCleanup.Throw(selected.Release(ends.Release(starts.Release())));

        // Assert
        Assert.NotEmpty(caseId);
        Assert.Equal(
            policy is GraphGeneratedWindowPolicy.SkipOccurrence
                ? 1
                : 0,
            validLogicalPositions);

        if (policy is GraphGeneratedWindowPolicy.Error)
        {
            Assert.Equal(
                GraphRecurrenceFailureReason.ReversedGeneratedWindow,
                Assert.IsType<GraphRecurrenceException>(failure)
                    .Reason);
        }
        else
        {
            Assert.Null(failure);
        }

        Assert.Equal(0, scope.RetainedRecords);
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
    public async Task ReadNextAsync_Rc008MixedSelectedPartnerError_CannotPublishAPartialSourceOccurrence()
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
            bounds: new GraphRecurrenceBounds(1, null, null));

        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 64 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var cursor = rule.Open(CalendarTestFixtures.Range(day, day.AddDays(3)), execution);
        GraphWindowBatch? batch = null;

        // Act
        var failure = await Record.ExceptionAsync(async () =>
            batch = await cursor.ReadNextAsync(1, TestContext.Current.CancellationToken));

        await cursor.DisposeAsync();

        // Assert
        Assert.Null(batch);
        Assert.Equal(
            GraphRecurrenceFailureReason.ReversedGeneratedWindow,
            Assert.IsType<GraphRecurrenceException>(failure)
                .Reason);

        Assert.False(cursor.Coverage.IsComplete);
        Assert.Equal(0, execution.RetainedRecords);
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

    [Theory]
    [InlineData(0L)]
    [InlineData(-1L)]
    [InlineData(null)]
    public void Prepare_Rc013Count_IsPositiveWhenSetAndOptionalOtherwise(
        long? count
    )
    {
        // Arrange
        var bounds = new GraphRecurrenceBounds(count, null, null);

        // Act
        var failure = Record.Exception(() => CalendarTestFixtures.Prepare(
            CalendarTestFixtures.UtcZone(),
            CalendarTestFixtures.Utc(2026, 1, 1),
            CalendarTestFixtures.Boundaries(9, 0, 10, 0),
            bounds: bounds));

        // Assert
        if (count is null)
        {
            Assert.Null(failure);
        }
        else
        {
            Assert.Equal(
                GraphRecurrenceFailureReason.InvalidOccurrenceCount,
                Assert.IsType<GraphRecurrenceException>(failure)
                    .Reason);
        }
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

    [Fact]
    public async Task DrainAsync_Rc017IndependentRules_KeepIndependentCountPrefixes()
    {
        // Arrange
        var zone = CalendarTestFixtures.UtcZone();
        var first = CalendarTestFixtures.Prepare(
            zone,
            CalendarTestFixtures.Utc(2026, 1, 1),
            CalendarTestFixtures.Boundaries(9, 0, 11, 0),
            bounds: new GraphRecurrenceBounds(1, null, null));

        var second = CalendarTestFixtures.Prepare(
            zone,
            CalendarTestFixtures.Utc(2026, 1, 1),
            CalendarTestFixtures.Boundaries(10, 0, 12, 0),
            bounds: new GraphRecurrenceBounds(1, null, null));

        var request = CalendarTestFixtures.Range(
            CalendarTestFixtures.Utc(2026, 1, 1),
            CalendarTestFixtures.Utc(2026, 1, 4));

        // Act
        var firstResult = await CalendarTestFixtures.DrainAsync(
            first,
            request,
            cuts: null,
            batchSize: 1,
            cancellationToken: TestContext.Current.CancellationToken);

        var secondResult = await CalendarTestFixtures.DrainAsync(
            second,
            request,
            cuts: null,
            batchSize: 1,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(
            CalendarTestFixtures.Range(
                CalendarTestFixtures.Utc(2026, 1, 1, 9),
                CalendarTestFixtures.Utc(2026, 1, 1, 11)),
            Assert.Single(firstResult.Ranges));

        Assert.Equal(
            CalendarTestFixtures.Range(
                CalendarTestFixtures.Utc(2026, 1, 1, 10),
                CalendarTestFixtures.Utc(2026, 1, 1, 12)),
            Assert.Single(secondResult.Ranges));
    }

    private static PreparedCalendarRecurrence Monthly(
        GraphMissingDay policy
    ) => CalendarTestFixtures.Prepare(
        CalendarTestFixtures.UtcZone(),
        CalendarTestFixtures.Utc(2026, 1, 1),
        CalendarTestFixtures.Boundaries(9, 0, 10, 0),
        new GraphCalendarPattern.Monthly(1, 31, policy),
        bounds: new GraphRecurrenceBounds(3, null, null));

    private static CalendarZoneSnapshot MixedPartnerZone(
        DateTime day
    )
    {
        var marker0 = TimeZoneInfo.TransitionTime.CreateFixedDateRule(DateTime.MinValue, 1, 1);
        var marker1 = TimeZoneInfo.TransitionTime.CreateFixedDateRule(DateTime.MinValue.AddMilliseconds(1), 1, 1);
        TimeZoneInfo.AdjustmentRule[] rules =
        [
            TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(
                DateTime.MinValue,
                day.AddTicks(20),
                TimeSpan.Zero,
                marker0,
                marker1,
                TimeSpan.FromTicks(90)),
            TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(
                day.AddTicks(21),
                day.AddTicks(25),
                TimeSpan.Zero,
                marker0,
                marker1,
                TimeSpan.FromTicks(85)),
            TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(
                day.AddTicks(26),
                day.AddTicks(34),
                TimeSpan.Zero,
                marker0,
                marker1,
                TimeSpan.FromTicks(70)),
            TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(
                day.AddTicks(35),
                DateTime.MaxValue.Date,
                TimeSpan.Zero,
                marker0,
                marker1,
                TimeSpan.FromTicks(100)),
        ];

        // WHY: Literal UTC labels make local tick100 invert to {10,30} and local tick110
        // invert to {20,25}. Corresponding pairs select one positive and one reversed window.
        return CalendarZonePreparation.Capture(
            TimeZoneInfo.CreateCustomTimeZone(
                "CalendarMixedPartners",
                TimeSpan.Zero,
                "CalendarMixedPartners",
                "Standard",
                "Daylight",
                rules));
    }
}
