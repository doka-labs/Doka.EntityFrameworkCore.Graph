namespace Doka.Graph.Tests;

public sealed class CalendarWindowCompositionTests
{
    [Theory]
    [InlineData(
        "CW001",
        90,
        210,
        -1,
        GraphClockGap.Error,
        30,
        90)]
    [InlineData(
        "CW002",
        90,
        0,
        120,
        GraphClockGap.Error,
        30,
        150)]
    [InlineData(
        "CW004",
        150,
        0,
        45,
        GraphClockGap.ShiftForward,
        90,
        135)]
    [InlineData(
        "CW005",
        150,
        195,
        -1,
        GraphClockGap.FirstValidAfter,
        60,
        75)]
    [InlineData(
        "CW006",
        150,
        0,
        45,
        GraphClockGap.FirstValidAfter,
        60,
        105)]
    [InlineData(
        "CW008",
        105,
        135,
        -1,
        GraphClockGap.ShiftForward,
        45,
        75)]
    [InlineData(
        "CW010",
        105,
        0,
        30,
        GraphClockGap.Error,
        45,
        75)]
    public void Compose_PositiveGapWindows_KeepTheDeclaredForm(
        string caseId,
        int startMinutes,
        int endMinutes,
        int durationMinutes,
        GraphClockGap gap,
        int expectedStart,
        int expectedEnd
    )
    {
        // Arrange
        var zone = CalendarTestFixtures.ClockZone();
        GraphCalendarWindow window = durationMinutes < 0
            ? new GraphCalendarWindow.LocalBoundaries(
                TimeSpan.FromMinutes(startMinutes),
                TimeSpan.FromMinutes(endMinutes),
                0)
            : new GraphCalendarWindow.StartWithDuration(
                TimeSpan.FromMinutes(startMinutes),
                TimeSpan.FromMinutes(durationMinutes));

        var rule = CalendarTestFixtures.Prepare(zone, CalendarTestFixtures.Utc(2026, 3, 29), window, gap: gap);
        var midnight = CalendarTestFixtures.Utc(2026, 3, 29);

        // Act
        var result = CalendarTestFixtures.Compose(rule, CalendarTestFixtures.Local(2026, 3, 29));

        // Assert
        Assert.NotEmpty(caseId);
        Assert.Equal(
            CalendarTestFixtures.Range(midnight.AddMinutes(expectedStart), midnight.AddMinutes(expectedEnd)),
            Assert.Single(result));
    }

    [Fact]
    public void Compose_Cw009Explicit_EndDayOffsetCrossesTheDateBoundary()
    {
        // Arrange
        var rule = CalendarTestFixtures.Prepare(
            CalendarTestFixtures.ClockZone(),
            CalendarTestFixtures.Utc(2026, 3, 28),
            CalendarTestFixtures.Boundaries(23, 0, 3, 0, 1));

        // Act
        var result = CalendarTestFixtures.Compose(rule, CalendarTestFixtures.Local(2026, 3, 28));

        // Assert
        Assert.Equal(
            CalendarTestFixtures.Range(
                CalendarTestFixtures.Utc(2026, 3, 28, 22),
                CalendarTestFixtures.Utc(2026, 3, 29, 1)),
            Assert.Single(result));
    }

    [Theory]
    [InlineData(false, 150, 195)]
    [InlineData(false, 105, 150)]
    [InlineData(true, 150, 45)]
    public void Compose_Cw011GapOmission_OmitsTheWholeSelectedOccurrence(
        bool duration,
        int start,
        int endOrDuration
    )
    {
        // Arrange
        GraphCalendarWindow window = duration
            ? new GraphCalendarWindow.StartWithDuration(
                TimeSpan.FromMinutes(start),
                TimeSpan.FromMinutes(endOrDuration))
            : new GraphCalendarWindow.LocalBoundaries(
                TimeSpan.FromMinutes(start),
                TimeSpan.FromMinutes(endOrDuration),
                0);

        var rule = CalendarTestFixtures.Prepare(
            CalendarTestFixtures.ClockZone(),
            CalendarTestFixtures.Utc(2026, 3, 29),
            window,
            gap: GraphClockGap.SkipOccurrence);

        // Act
        var result = CalendarTestFixtures.Compose(rule, CalendarTestFixtures.Local(2026, 3, 29));

        // Assert
        Assert.Empty(result);
    }

    [Theory]
    [InlineData(false, 150, 195)]
    [InlineData(false, 105, 150)]
    [InlineData(true, 150, 45)]
    public void Compose_Cw012GapFailure_RemainsAResolutionFailure(
        bool duration,
        int start,
        int endOrDuration
    )
    {
        // Arrange
        GraphCalendarWindow window = duration
            ? new GraphCalendarWindow.StartWithDuration(
                TimeSpan.FromMinutes(start),
                TimeSpan.FromMinutes(endOrDuration))
            : new GraphCalendarWindow.LocalBoundaries(
                TimeSpan.FromMinutes(start),
                TimeSpan.FromMinutes(endOrDuration),
                0);

        var rule = CalendarTestFixtures.Prepare(
            CalendarTestFixtures.ClockZone(),
            CalendarTestFixtures.Utc(2026, 3, 29),
            window);

        // Act
        var failure = Record.Exception(() => CalendarTestFixtures.Compose(
            rule,
            CalendarTestFixtures.Local(2026, 3, 29)));

        // Assert
        Assert.Equal(
            GraphRecurrenceFailureReason.NonexistentLocalTime,
            Assert.IsType<GraphRecurrenceException>(failure)
                .Reason);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Prepare_Cw013ZeroTraversalDuration_DoesNotImplyZeroAvailabilityDuration(
        long ticks
    )
    {
        // Arrange
        var window = new GraphCalendarWindow.StartWithDuration(TimeSpan.Zero, TimeSpan.FromTicks(ticks));

        // Act
        var failure = Record.Exception(() => CalendarTestFixtures.Prepare(
            CalendarTestFixtures.UtcZone(),
            CalendarTestFixtures.Utc(2026, 1, 1),
            window));

        // Assert
        Assert.Equal(
            GraphRecurrenceFailureReason.InvalidCalendarWindow,
            Assert.IsType<GraphRecurrenceException>(failure)
                .Reason);
    }

    [Theory]
    [InlineData("CP001", GraphBoundaryPairing.Outer, 135, 165, 15, 105)]
    [InlineData("CP003", GraphBoundaryPairing.Corresponding, 105, 150, -15, 90)]
    [InlineData("CP004", GraphBoundaryPairing.Corresponding, 150, 195, 30, 135)]
    [InlineData("CP005", GraphBoundaryPairing.Corresponding, 90, 210, -30, 150)]
    [InlineData("CP005", GraphBoundaryPairing.Outer, 90, 210, -30, 150)]
    public async Task DrainAsync_FoldPairing_ProducesTheDeclaredContinuousUnion(
        string caseId,
        GraphBoundaryPairing pairing,
        int localStart,
        int localEnd,
        int expectedStart,
        int expectedEnd
    )
    {
        // Arrange
        var midnight = CalendarTestFixtures.Utc(2026, 10, 25);
        var rule = CalendarTestFixtures.Prepare(
            CalendarTestFixtures.ClockZone(),
            midnight,
            new GraphCalendarWindow.LocalBoundaries(
                TimeSpan.FromMinutes(localStart),
                TimeSpan.FromMinutes(localEnd),
                0,
                pairing),
            fold: GraphClockFold.Both,
            bounds: new GraphRecurrenceBounds(1, null, null));

        // Act
        var result = await CalendarTestFixtures.DrainAsync(
            rule,
            CalendarTestFixtures.Range(midnight.AddDays(-1), midnight.AddDays(1)),
            cuts: null,
            batchSize: 1,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.NotEmpty(caseId);
        Assert.Equal(
            CalendarTestFixtures.Range(midnight.AddMinutes(expectedStart), midnight.AddMinutes(expectedEnd)),
            Assert.Single(result.Ranges));

        Assert.Equal(0, result.Retained);
    }

    [Theory]
    [InlineData("CP002")]
    [InlineData("CP008")]
    public async Task DrainAsync_CorrespondingFold_DoesNotConstructAnInvalidCrossPair(
        string caseId
    )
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
            CalendarTestFixtures.Range(midnight, midnight.AddDays(1)),
            cuts: null,
            batchSize: 1,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.NotEmpty(caseId);
        Assert.Equal(
            new[]
            {
                CalendarTestFixtures.Range(midnight.AddMinutes(15), midnight.AddMinutes(45)),
                CalendarTestFixtures.Range(midnight.AddMinutes(75), midnight.AddMinutes(105)),
            },
            result.Ranges);
    }

    [Theory]
    [InlineData(GraphBoundaryPairing.Corresponding)]
    [InlineData(GraphBoundaryPairing.Outer)]
    public void AddBoundaries_Cp006NonHourFold_UsesItsActualThirtyMinuteDifference(
        GraphBoundaryPairing pairing
    )
    {
        // Arrange
        var scope = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 8 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var midnight = CalendarTestFixtures.Utc(2026, 10, 25);
        var starts = CalendarClockCandidates.Create(
            scope,
            midnight.AddMinutes(35)
                .Ticks,
            midnight.AddMinutes(65)
                .Ticks);

        var ends = CalendarClockCandidates.Create(
            scope,
            midnight.AddMinutes(45)
                .Ticks,
            midnight.AddMinutes(75)
                .Ticks);

        var selected = new CalendarResolvedOccurrence(scope);

        // Act
        CalendarWindowComposer.AddBoundaries(
            ref selected,
            ref starts,
            ref ends,
            pairing,
            GraphGeneratedWindowPolicy.Error);

        var count = selected.Count;
        var firstStart = selected.StartAt(0);
        var firstEnd = selected.EndAt(0);
        var lastEnd = selected.EndAt(count - 1);
        GraphReadCleanup.Throw(selected.Release(ends.Release(starts.Release())));

        // Assert
        Assert.Equal(
            pairing is GraphBoundaryPairing.Outer
                ? 1
                : 2,
            count);

        Assert.Equal(
            midnight.AddMinutes(35)
                .Ticks,
            firstStart);

        Assert.Equal(
            midnight.AddMinutes(
                    pairing is GraphBoundaryPairing.Outer
                        ? 75
                        : 45)
                .Ticks,
            firstEnd);

        Assert.Equal(
            midnight.AddMinutes(75)
                .Ticks,
            lastEnd);

        Assert.Equal(0, scope.RetainedRecords);
    }

    [Theory]
    [InlineData("CP007", GraphClockFold.Both, 135, 2, 15, 75)]
    [InlineData("CF007", GraphClockFold.Both, 150, 2, 30, 90)]
    [InlineData("EarlierDuration", GraphClockFold.Earlier, 135, 1, 15, 15)]
    [InlineData("LaterDuration", GraphClockFold.Later, 135, 1, 75, 75)]
    public void Compose_Duration_FormUsesEachChosenFoldStartWithoutAPairing(
        string caseId,
        GraphClockFold fold,
        int localStart,
        int count,
        int firstStart,
        int lastStart
    )
    {
        // Arrange
        var midnight = CalendarTestFixtures.Utc(2026, 10, 25);
        var rule = CalendarTestFixtures.Prepare(
            CalendarTestFixtures.ClockZone(),
            midnight,
            new GraphCalendarWindow.StartWithDuration(TimeSpan.FromMinutes(localStart), TimeSpan.FromMinutes(20)),
            fold: fold);

        // Act
        var result = CalendarTestFixtures.Compose(rule, CalendarTestFixtures.Local(2026, 10, 25));

        // Assert
        Assert.NotEmpty(caseId);
        Assert.Equal(count, result.Length);
        Assert.Equal(
            CalendarTestFixtures.Range(
                midnight.AddMinutes(firstStart),
                midnight.AddMinutes(firstStart + 20)),
            result[0]);

        Assert.Equal(
            CalendarTestFixtures.Range(
                midnight.AddMinutes(lastStart),
                midnight.AddMinutes(lastStart + 20)),
            result[^1]);
    }

    [Fact]
    public void Prepare_BothBoundaries_RequireTheirExplicitPairing()
    {
        // Arrange
        var window = CalendarTestFixtures.Boundaries(2, 15, 2, 45);

        // Act
        var failure = Record.Exception(() => CalendarTestFixtures.Prepare(
            CalendarTestFixtures.UtcZone(),
            CalendarTestFixtures.Utc(2026, 1, 1),
            window,
            fold: GraphClockFold.Both));

        // Assert
        Assert.Equal(
            GraphRecurrenceFailureReason.InvalidClockPolicy,
            Assert.IsType<GraphRecurrenceException>(failure)
                .Reason);
    }

    [Fact]
    public void Prepare_Cp009MissingRequiredWindow_CannotReachOuterPairing()
    {
        // Arrange
        // WHY: Both TimeSpan boundaries are mandatory constructor arguments. A missing required
        // window is the runtime-representable incomplete form; pairing cannot manufacture it.
        var raw = new GraphRecurrence.Calendar(
            new GraphCalendarPattern.Daily(1),
            "UTC",
            CalendarTestFixtures.Utc(2026, 1, 1),
            null!,
            new GraphClockResolution(GraphClockGap.Error, GraphClockFold.Both),
            GraphGeneratedWindowPolicy.Error);

        // Act
        var failure = Record.Exception(() => GraphRecurrencePreparation.Prepare(raw, CalendarTestFixtures.UtcZone()));

        // Assert
        Assert.IsType<ArgumentNullException>(failure);
    }

    [Fact]
    public void AddBoundaries_Cp012CorrespondingPairing_UsesUtcOrderRatherThanInputOrder()
    {
        // Arrange
        var scope = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 8 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var starts = CalendarClockCandidates.Create(scope, 75, 15);
        var ends = CalendarClockCandidates.Create(scope, 105, 45);
        var selected = new CalendarResolvedOccurrence(scope);

        // Act
        CalendarWindowComposer.AddBoundaries(
            ref selected,
            ref starts,
            ref ends,
            GraphBoundaryPairing.Corresponding,
            GraphGeneratedWindowPolicy.Error);

        var first = (selected.StartAt(0), selected.EndAt(0));
        var second = (selected.StartAt(1), selected.EndAt(1));
        GraphReadCleanup.Throw(selected.Release(ends.Release(starts.Release())));

        // Assert
        Assert.Equal((15, 45), first);
        Assert.Equal((75, 105), second);
        Assert.Equal(0, scope.RetainedRecords);
    }
}
