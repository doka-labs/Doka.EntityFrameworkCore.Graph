namespace Doka.Graph.Tests;

public sealed class CalendarBoundsTests
{
    [Theory]
    [InlineData(
        "RB001",
        79200,
        93600,
        86400,
        -1,
        79200,
        93600)]
    [InlineData(
        "RB002",
        79200,
        93600,
        -1,
        86400,
        79200,
        86400)]
    [InlineData(
        "RB003",
        32400,
        39600,
        32400,
        -1,
        32400,
        39600)]
    [InlineData(
        "RB004",
        32401,
        39600,
        32400,
        -1,
        -1,
        -1)]
    [InlineData(
        "RB005",
        36000,
        39600,
        -1,
        36000,
        -1,
        -1)]
    [InlineData(
        "RB006",
        32400,
        36000,
        -1,
        36000,
        32400,
        36000)]
    [InlineData(
        "RB007",
        32400,
        39600,
        36000,
        36000,
        32400,
        36000)]
    [InlineData(
        "RB007",
        36000,
        39600,
        36000,
        36000,
        -1,
        -1)]
    [InlineData(
        "RB008",
        32400,
        43200,
        39600,
        36000,
        32400,
        36000)]
    public async Task DrainAsync_CalendarBounds_KeepOriginalStartAndHardEndIndependent(
        string caseId,
        int start,
        int end,
        int lastStart,
        int hardEnd,
        int expectedStart,
        int expectedEnd
    )
    {
        // Arrange
        var day = CalendarTestFixtures.Utc(2026, 10, 30);
        var rule = CalendarTestFixtures.Prepare(
            CalendarTestFixtures.UtcZone(),
            day,
            new GraphCalendarWindow.StartWithDuration(TimeSpan.FromSeconds(start), TimeSpan.FromSeconds(end - start)),
            bounds: new GraphRecurrenceBounds(
                1,
                lastStart < 0
                    ? null
                    : day.AddSeconds(lastStart),
                hardEnd < 0
                    ? null
                    : day.AddSeconds(hardEnd)));

        // Act
        var result = await CalendarTestFixtures.DrainAsync(
            rule,
            CalendarTestFixtures.Range(day, day.AddDays(2)),
            cuts: null,
            batchSize: 1,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.NotEmpty(caseId);

        if (expectedStart < 0)
        {
            Assert.Empty(result.Ranges);
        }
        else
        {
            Assert.Equal(
                CalendarTestFixtures.Range(day.AddSeconds(expectedStart), day.AddSeconds(expectedEnd)),
                Assert.Single(result.Ranges));
        }

        Assert.True(result.Coverage.IsComplete);
        Assert.Equal(0, result.Retained);
    }

    [Theory]
    [InlineData("RB009", false)]
    [InlineData("RB010", true)]
    public async Task DrainAsync_AContributionBound_NeverRefillsCount(
        string caseId,
        bool hardEnd
    )
    {
        // Arrange
        var day = CalendarTestFixtures.Utc(2026, 10, 30);
        var rule = CalendarTestFixtures.Prepare(
            CalendarTestFixtures.UtcZone(),
            day,
            CalendarTestFixtures.Boundaries(22, 0, 2, 0, 1),
            bounds: new GraphRecurrenceBounds(
                2,
                hardEnd
                    ? null
                    : day.AddDays(1),
                hardEnd
                    ? day
                        .AddDays(1)
                        .AddHours(23)
                    : null));

        // Act
        var result = await CalendarTestFixtures.DrainAsync(
            rule,
            CalendarTestFixtures.Range(day, day.AddDays(4)),
            cuts: null,
            batchSize: 1,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.NotEmpty(caseId);
        Assert.Equal(CalendarTestFixtures.Range(day.AddHours(22), day.AddHours(26)), result.Ranges[0]);
        Assert.Equal(
            hardEnd
                ? 2
                : 1,
            result.Ranges.Length);

        if (hardEnd)
        {
            Assert.Equal(CalendarTestFixtures.Range(day.AddHours(46), day.AddHours(47)), result.Ranges[1]);
        }
    }

    [Theory]
    [InlineData("RB011", false, GraphBoundaryPairing.Corresponding, 45)]
    [InlineData("RB012", true, GraphBoundaryPairing.Corresponding, 30)]
    [InlineData("RB013", false, GraphBoundaryPairing.Outer, 105)]
    public async Task DrainAsync_FoldContributionBounds_AreAppliedAfterPairing(
        string caseId,
        bool hardEnd,
        GraphBoundaryPairing pairing,
        int expectedEnd
    )
    {
        // Arrange
        var day = CalendarTestFixtures.Utc(2026, 10, 25);
        var bound = day.AddMinutes(30);
        var rule = CalendarTestFixtures.Prepare(
            CalendarTestFixtures.ClockZone(),
            day,
            CalendarTestFixtures.Boundaries(2, 15, 2, 45, pairing: pairing),
            fold: GraphClockFold.Both,
            bounds: new GraphRecurrenceBounds(
                1,
                hardEnd
                    ? null
                    : bound,
                hardEnd
                    ? bound
                    : null));

        // Act
        var result = await CalendarTestFixtures.DrainAsync(
            rule,
            CalendarTestFixtures.Range(day, day.AddDays(2)),
            cuts: null,
            batchSize: 1,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.NotEmpty(caseId);
        Assert.Equal(
            CalendarTestFixtures.Range(day.AddMinutes(15), day.AddMinutes(expectedEnd)),
            Assert.Single(result.Ranges));
    }

    [Fact]
    public async Task DrainAsync_Rb014LaterExceptionFragment_KeepsItsOriginalOccurrenceStartDecision()
    {
        // Arrange
        var day = CalendarTestFixtures.Utc(2026, 10, 30);
        var rule = CalendarTestFixtures.Prepare(
            CalendarTestFixtures.UtcZone(),
            day,
            CalendarTestFixtures.Boundaries(9, 0, 12, 0),
            bounds: new GraphRecurrenceBounds(1, day.AddHours(10), null));

        var cuts = GraphWindowSet.Create([new GraphTimeWindow(day.AddHours(9), day.AddHours(11))]);

        // Act
        var result = await CalendarTestFixtures.DrainAsync(
            rule,
            CalendarTestFixtures.Range(day, day.AddDays(1)),
            cuts,
            batchSize: 1,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(CalendarTestFixtures.Range(day.AddHours(11), day.AddHours(12)), Assert.Single(result.Ranges));
    }

    [Fact]
    public async Task DrainAsync_RB015OneRulesHard_EndDoesNotLimitAnotherRule()
    {
        // Arrange
        var day = CalendarTestFixtures.Utc(2026, 10, 30);
        var zone = CalendarTestFixtures.UtcZone();
        var first = CalendarTestFixtures.Prepare(
            zone,
            day,
            CalendarTestFixtures.Boundaries(9, 0, 12, 0),
            bounds: new GraphRecurrenceBounds(1, null, day.AddHours(10)));

        var second = CalendarTestFixtures.Prepare(
            zone,
            day,
            CalendarTestFixtures.Boundaries(11, 0, 12, 0),
            bounds: new GraphRecurrenceBounds(1, null, null));

        var request = CalendarTestFixtures.Range(day, day.AddDays(1));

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
        Assert.Equal(CalendarTestFixtures.Range(day.AddHours(9), day.AddHours(10)), Assert.Single(firstResult.Ranges));
        Assert.Equal(
            CalendarTestFixtures.Range(day.AddHours(11), day.AddHours(12)),
            Assert.Single(secondResult.Ranges));
    }

    [Fact]
    public async Task CollectAsync_Rb016AdditionalBound_CannotConcealANeededGeneratedWindowFailure()
    {
        // Arrange
        var day = CalendarTestFixtures.Utc(2026, 3, 29);
        var rule = CalendarTestFixtures.Prepare(
            CalendarTestFixtures.ClockZone(),
            day,
            CalendarTestFixtures.Boundaries(2, 30, 3, 15),
            gap: GraphClockGap.ShiftForward,
            bounds: new GraphRecurrenceBounds(1, null, day.AddHours(4)));

        var scope = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 4096 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var cursor = rule.Open(CalendarTestFixtures.Range(day, day.AddDays(1)), scope);

        // Act
        var failure = await Record.ExceptionAsync(async () =>
            await GraphRecurrenceTestFixtures.CollectAsync(
                cursor,
                1,
                cancellationToken: TestContext.Current.CancellationToken));

        await cursor.DisposeAsync();

        // Assert
        Assert.Equal(
            GraphRecurrenceFailureReason.ReversedGeneratedWindow,
            Assert.IsType<GraphRecurrenceException>(failure)
                .Reason);

        Assert.False(cursor.Coverage.IsComplete);
        Assert.Equal(0, scope.RetainedRecords);
    }

    [Fact]
    public async Task DrainAsync_Rb017QueryAfterLastStart_StillFindsAnEarlierLongWindow()
    {
        // Arrange
        var day = CalendarTestFixtures.Utc(2026, 10, 30);
        var rule = CalendarTestFixtures.Prepare(
            CalendarTestFixtures.UtcZone(),
            day,
            CalendarTestFixtures.Boundaries(9, 0, 12, 0),
            bounds: new GraphRecurrenceBounds(1, day.AddHours(10), null));

        var request = CalendarTestFixtures.Range(
            day.AddHours(11),
            day
                .AddHours(11)
                .AddMinutes(30));

        // Act
        var result = await CalendarTestFixtures.DrainAsync(
            rule,
            request,
            cuts: null,
            batchSize: 1,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(request, Assert.Single(result.Ranges));
        Assert.True(result.Coverage.IsComplete);
    }

    [Fact]
    public async Task DrainAsync_NoCount_SeekRetainsLongWindowsBeginningManyDaysBeforeTheQuery()
    {
        // Arrange
        var day = CalendarTestFixtures.Utc(9000, 1, 1);
        var rule = CalendarTestFixtures.Prepare(
            CalendarTestFixtures.UtcZone(),
            CalendarTestFixtures.Utc(1, 1, 1),
            new GraphCalendarWindow.StartWithDuration(TimeSpan.Zero, TimeSpan.FromDays(20)),
            new GraphCalendarPattern.Daily(30));

        // WHY: Seek to the preceding complete 30-day period using intentional integer floor arithmetic.
        const long periodTicks = 30L * TimeSpan.TicksPerDay;
        var completedPeriods = day.Ticks / periodTicks;
        var start = CalendarTestFixtures
            .Utc(1, 1, 1)
            .AddTicks(completedPeriods * periodTicks);

        var request = CalendarTestFixtures.Range(start.AddDays(19), start.AddDays(21));

        // Act
        var result = await CalendarTestFixtures.DrainAsync(
            rule,
            request,
            cuts: null,
            batchSize: 1,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(CalendarTestFixtures.Range(start.AddDays(19), start.AddDays(20)), Assert.Single(result.Ranges));
        Assert.True(result.Coverage.IsComplete);
    }

    [Fact]
    public async Task DrainAsync_NoCount_SeekDoesNotResolveAProvedPastWindowOutsideTheUtcAxis()
    {
        // Arrange
        var zone = TimeZoneInfo.CreateCustomTimeZone(
            "Calendar-fixed-plus14",
            TimeSpan.FromHours(14),
            "Calendar fixed plus14",
            "Calendar fixed plus14");

        var snapshot = new CalendarZoneSnapshot(
            zone,
            TimeSpan.FromHours(14)
                .Ticks,
            []);

        var rule = CalendarTestFixtures.Prepare(
            snapshot,
            CalendarTestFixtures.Utc(1, 1, 1),
            CalendarTestFixtures.Boundaries(9, 0, 10, 0));

        var request = CalendarTestFixtures.Range(CalendarTestFixtures.Utc(1, 1, 2), CalendarTestFixtures.Utc(1, 1, 3));

        // Act
        var result = await CalendarTestFixtures.DrainAsync(
            rule,
            request,
            cuts: null,
            batchSize: 1,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(
            CalendarTestFixtures.Range(
                CalendarTestFixtures.Utc(1, 1, 2, 19),
                CalendarTestFixtures.Utc(1, 1, 2, 20)),
            Assert.Single(result.Ranges));

        Assert.True(result.Coverage.IsComplete);
        Assert.Equal(0, result.Retained);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(2L)]
    public async Task CollectAsync_OnlyCountHistory_NeedsAnEarlierMissingDayOutsideRequestedCoverage(
        long? count
    )
    {
        // Arrange
        var rule = CalendarTestFixtures.Prepare(
            CalendarTestFixtures.UtcZone(),
            CalendarTestFixtures.Utc(2026, 1, 1),
            CalendarTestFixtures.Boundaries(9, 0, 10, 0),
            new GraphCalendarPattern.Monthly(1, 31, GraphMissingDay.Error),
            bounds: new GraphRecurrenceBounds(count, null, null));

        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 64 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var request = CalendarTestFixtures.Range(
            CalendarTestFixtures.Utc(2026, 3, 1),
            CalendarTestFixtures.Utc(2026, 3, 2));

        var cursor = rule.Open(request, execution);
        GraphTickRange[]? result = null;

        // Act
        var failure = await Record.ExceptionAsync(async () =>
            result = await GraphRecurrenceTestFixtures.CollectAsync(
                cursor,
                1,
                cancellationToken: TestContext.Current.CancellationToken));

        await cursor.DisposeAsync();

        // Assert
        if (count is null)
        {
            Assert.Null(failure);
            Assert.Empty(Assert.IsType<GraphTickRange[]>(result));
            Assert.True(cursor.Coverage.IsComplete);
        }
        else
        {
            Assert.Equal(
                GraphRecurrenceFailureReason.MissingCalendarDay,
                Assert.IsType<GraphRecurrenceException>(failure)
                    .Reason);

            Assert.False(cursor.Coverage.IsComplete);
        }

        Assert.Equal(0, execution.RetainedRecords);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DrainAsync_NoCountPastPositionProof_PreservesLongCarryIn(
        bool elapsedDuration
    )
    {
        // Arrange
        GraphCalendarWindow window = elapsedDuration
            ? new GraphCalendarWindow.StartWithDuration(TimeSpan.FromHours(9), TimeSpan.FromHours(72))
            : CalendarTestFixtures.Boundaries(23, 0, 1, 0, 2);

        var rule = CalendarTestFixtures.Prepare(
            CalendarTestFixtures.UtcZone(),
            CalendarTestFixtures.Utc(2026, 1, 1),
            window,
            new GraphCalendarPattern.Monthly(1, 31, GraphMissingDay.LastDay));

        var request = CalendarTestFixtures.Range(
            CalendarTestFixtures.Utc(2026, 3, 1),
            CalendarTestFixtures.Utc(2026, 3, 1, 2));

        // Act
        var result = await CalendarTestFixtures.DrainAsync(
            rule,
            request,
            cuts: null,
            batchSize: 1,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(request, Assert.Single(result.Ranges));
        Assert.True(result.Coverage.IsComplete);
        Assert.Equal(0, result.Retained);
    }

    [Fact]
    public async Task DrainAsync_NoCountPastPositionProof_PreservesShiftedLaterFoldPartner()
    {
        // Arrange
        var day = CalendarTestFixtures.Utc(2026, 7, 1);
        var zone = CalendarZonePreparation.Capture(
            CalendarReferenceOracle.Steps(
                day.Ticks + 100,
                day.Ticks + 125,
                0,
                10,
                -10));

        var rule = CalendarTestFixtures.Prepare(
            zone,
            day,
            new GraphCalendarWindow.StartWithDuration(TimeSpan.FromTicks(105), TimeSpan.FromTicks(1)),
            gap: GraphClockGap.ShiftForward,
            fold: GraphClockFold.Both);

        var request = new GraphTickRange(day.Ticks + 120, day.Ticks + 126);

        // Act
        var result = await CalendarTestFixtures.DrainAsync(
            rule,
            request,
            cuts: null,
            batchSize: 1,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        // WHY: Literal images leave [100,110) empty; shifting105 to115 yields inverses105 and125.
        // The later partner ends at126, beyond nominal106-minus-minOffset116.
        Assert.Equal(new GraphTickRange(day.Ticks + 125, day.Ticks + 126), Assert.Single(result.Ranges));
        Assert.True(result.Coverage.IsComplete);
        Assert.Equal(0, result.Retained);
    }

    [Theory]
    [InlineData(9, GraphRecurrenceFailureReason.ReversedGeneratedWindow)]
    [InlineData(10, GraphRecurrenceFailureReason.EmptyGeneratedWindow)]
    public async Task CollectAsync_NoCountPastPositionProof_DoesNotHideANeededNonpositiveSelectedWindow(
        int endHour,
        GraphRecurrenceFailureReason reason
    )
    {
        // Arrange
        var day = CalendarTestFixtures.Utc(2026, 1, 1);
        var rule = CalendarTestFixtures.Prepare(
            CalendarTestFixtures.UtcZone(),
            day,
            CalendarTestFixtures.Boundaries(10, 0, endHour, 0));

        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 64 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var cursor = rule.Open(CalendarTestFixtures.Range(day.AddHours(10), day.AddHours(11)), execution);

        // Act
        var failure = await Record.ExceptionAsync(async () =>
            await GraphRecurrenceTestFixtures.CollectAsync(
                cursor,
                1,
                cancellationToken: TestContext.Current.CancellationToken));

        await cursor.DisposeAsync();

        // Assert
        Assert.Equal(
            reason,
            Assert.IsType<GraphRecurrenceException>(failure)
                .Reason);

        Assert.False(cursor.Coverage.IsComplete);
        Assert.Equal(0, execution.RetainedRecords);
    }
}
