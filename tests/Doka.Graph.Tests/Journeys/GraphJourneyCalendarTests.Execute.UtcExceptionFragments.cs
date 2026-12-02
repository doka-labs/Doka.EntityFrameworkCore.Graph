namespace Doka.Graph.Tests;

public sealed partial class GraphJourneyCalendarTests
{
    [Theory]
    [InlineData(12)]
    [InlineData(32)]
    public async Task Execute_UtcExceptionFragments_RetainTheOriginalElapsedTemplatePhase(
        long departure
    )
    {
        // Arrange
        var rule = GraphDurationContributionTests.Rule(10, 20, 20, 2);
        var cuts = new JourneyLiteralAvailability(
        [
            new GraphJourneyTemporalRange(10, 12), new GraphJourneyTemporalRange(30, 32),
        ]);

        var template = GraphRecurringDurationTemplate.Create(
            [new GraphDurationSection.Affine(new GraphTimeWindow(Utc(10), Utc(20)), TimeSpan.Zero, Utc(10), 1, 1)],
            Utc(10));

        var source = Source(
            new GraphRecurringDurationSource(template, rule, cuts),
            new GraphRecurrenceAvailabilitySource(rule, cuts));

        var request = Exact(departure);

        // Act
        var result = await Execute(
            source,
            request,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.NotNull(result.Journey);
        Assert.Equal(2, result.Journey.Duration.Ticks);
        Assert.Equal(departure + 2, result.Journey.ArrivalUtc.Ticks);
        Assert.Equal(0, source.LastExecution!.RetainedRecords);
    }

    [Fact]
    public async Task Execute_ConnectedAvailability_DoesNotResetTheNextOriginalDurationOrigin()
    {
        // Arrange
        var rule = GraphDurationContributionTests.Rule(0, 3, 3, 2);
        var template = GraphDurationContributionTests.Template(
            new GraphDurationSection.Affine(
                new GraphTimeWindow(Utc(0), Utc(3)),
                TimeSpan.FromTicks(1),
                Utc(0),
                1,
                1));

        var source = Source(
            new GraphRecurringDurationSource(template, rule),
            new GraphRecurrenceAvailabilitySource(rule));

        // Act
        var result = await Execute(
            source,
            Exact(4),
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.NotNull(result.Journey);
        Assert.Equal(2, result.Journey.Duration.Ticks);
        Assert.Equal(6, result.Journey.ArrivalUtc.Ticks);
        Assert.Equal(0, source.LastExecution!.RetainedRecords);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Execute_ShiftBeforeClipping_PreservesAnEmptyPrototypeAndItsRawConflict(
        bool conflict
    )
    {
        // Arrange
        GraphDurationSection[] sections = conflict
            ?
            [
                new GraphDurationSection.Constant(new GraphTimeWindow(null, Utc(0)), TimeSpan.FromTicks(1)),
                new GraphDurationSection.Constant(new GraphTimeWindow(Utc(0), Utc(1)), TimeSpan.FromTicks(2)),
            ]
            : [new GraphDurationSection.Constant(new GraphTimeWindow(null, Utc(0)), TimeSpan.FromTicks(1))];

        var rule = GraphDurationContributionTests.Rule(
            null,
            conflict
                ? 1
                : 0,
            1,
            2);

        var template = GraphRecurringDurationTemplate.Create(sections, Utc(0));
        var source = Source(
            new GraphRecurringDurationSource(template, rule),
            new GraphRecurrenceAvailabilitySource(rule));

        GraphJourneyResult<string, string, int>? result = null;

        // Act
        var error = await Record.ExceptionAsync(async () => result = await Execute(
            source,
            Exact(0),
            cancellationToken: TestContext.Current.CancellationToken));

        // Assert
        Assert.Equal(0, source.LastExecution!.RetainedRecords);

        if (conflict)
        {
            Assert.Equal(
                GraphDurationFailureReason.ConflictingSections,
                Assert.IsType<GraphDurationException>(error)
                    .DurationReason);
        }
        else
        {
            Assert.Null(error);
            Assert.NotNull(result);
            Assert.NotNull(result.Journey);
            Assert.Equal(1, result.Journey.ArrivalUtc.Ticks);
        }
    }

    [Fact]
    public async Task Execute_GeneratedFiniteK_StillContainsTheLastRepresentableDeparture()
    {
        // Arrange
        var maximum = DateTime.MaxValue.Ticks;
        var rule = GraphDurationContributionTests.Rule(maximum - 1, maximum, 1, 2);
        var template = GraphDurationContributionTests.Template(
            new GraphDurationSection.Constant(new GraphTimeWindow(Utc(maximum - 1), Utc(maximum)), TimeSpan.Zero));

        var source = Source(
            new GraphRecurringDurationSource(template, rule),
            new GraphRecurrenceAvailabilitySource(rule));

        // Act
        var result = await Execute(
            source,
            Exact(maximum),
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.NotNull(result.Journey);
        Assert.Equal(maximum, result.Journey.ArrivalUtc.Ticks);
        Assert.Equal(TimeSpan.Zero, result.Journey.Duration);
        Assert.Equal(0, source.LastExecution!.RetainedRecords);
    }

    [Theory]
    [InlineData(GraphClockGap.SkipOccurrence, 90, false)]
    [InlineData(GraphClockGap.ShiftForward, 90, true)]
    [InlineData(GraphClockGap.FirstValidAfter, 60, true)]
    [InlineData(GraphClockGap.Error, 90, false)]
    public async Task Execute_CalendarGapPolicies_RemainExplicitThroughTheJourneyTerminal(
        GraphClockGap gap,
        int utcMinute,
        bool exists
    )
    {
        // Arrange
        var day = CalendarTestFixtures.Utc(2026, 3, 29);
        var rule = CalendarTestFixtures.Prepare(
            CalendarTestFixtures.ClockZone(),
            day,
            new GraphCalendarWindow.StartWithDuration(TimeSpan.FromMinutes(150), TimeSpan.FromMinutes(10)),
            gap: gap,
            bounds: new GraphRecurrenceBounds(1, null, null));

        var source = ConstantCalendar(rule, 1);
        GraphJourneyResult<string, string, int>? result = null;

        // Act
        var error = await Record.ExceptionAsync(async () =>
            result = await Execute(
                source,
                Exact(
                    day.AddMinutes(utcMinute)
                        .Ticks),
                cancellationToken: TestContext.Current.CancellationToken));

        // Assert
        Assert.Equal(0, source.LastExecution!.RetainedRecords);

        if (gap is GraphClockGap.Error)
        {
            Assert.Equal(
                GraphRecurrenceFailureReason.NonexistentLocalTime,
                Assert.IsType<GraphRecurrenceException>(error)
                    .Reason);
        }
        else
        {
            Assert.Null(error);
            Assert.Equal(exists, result?.Exists);
        }
    }

    [Theory]
    [InlineData(GraphClockFold.Earlier, 16, true)]
    [InlineData(GraphClockFold.Earlier, 76, false)]
    [InlineData(GraphClockFold.Later, 16, false)]
    [InlineData(GraphClockFold.Later, 76, true)]
    [InlineData(GraphClockFold.Both, 16, true)]
    [InlineData(GraphClockFold.Both, 76, true)]
    [InlineData(GraphClockFold.Error, 16, false)]
    public async Task Execute_CalendarFoldPartners_ShareCountButKeepTheirOwnElapsedPhase(
        GraphClockFold fold,
        int utcMinute,
        bool exists
    )
    {
        // Arrange
        var day = CalendarTestFixtures.Utc(2026, 10, 25);
        var rule = CalendarTestFixtures.Prepare(
            CalendarTestFixtures.ClockZone(),
            day,
            new GraphCalendarWindow.StartWithDuration(TimeSpan.FromMinutes(135), TimeSpan.FromMinutes(10)),
            fold: fold,
            bounds: new GraphRecurrenceBounds(1, null, null));

        var template = GraphDurationContributionTests.Template(
            new GraphDurationSection.Affine(
                new GraphTimeWindow(Utc(0), Utc(TimeSpan.TicksPerHour)),
                TimeSpan.FromTicks(1),
                Utc(0),
                1,
                TimeSpan.TicksPerMinute));

        var source = Source(
            new GraphRecurringDurationSource(template, rule),
            new GraphRecurrenceAvailabilitySource(rule));

        GraphJourneyResult<string, string, int>? result = null;

        // Act
        var error = await Record.ExceptionAsync(async () =>
            result = await Execute(
                source,
                Exact(
                    day.AddMinutes(utcMinute)
                        .Ticks),
                cancellationToken: TestContext.Current.CancellationToken));

        // Assert
        Assert.Equal(0, source.LastExecution!.RetainedRecords);

        if (fold is GraphClockFold.Error)
        {
            Assert.Equal(
                GraphRecurrenceFailureReason.AmbiguousLocalTime,
                Assert.IsType<GraphRecurrenceException>(error)
                    .Reason);
        }
        else
        {
            Assert.Null(error);
            Assert.Equal(exists, result?.Exists);

            if (exists)
            {
                Assert.NotNull(result);
                Assert.NotNull(result.Journey);
                Assert.Equal(2, result.Journey.Duration.Ticks);
            }
        }
    }

    [Theory]
    [InlineData(false, GraphGeneratedWindowPolicy.SkipOccurrence)]
    [InlineData(false, GraphGeneratedWindowPolicy.Error)]
    [InlineData(true, GraphGeneratedWindowPolicy.SkipOccurrence)]
    [InlineData(true, GraphGeneratedWindowPolicy.Error)]
    public async Task Execute_EmptyAndReversedGeneratedWindows_KeepTheirDistinctErrorOrSkipContract(
        bool reversed,
        GraphGeneratedWindowPolicy policy
    )
    {
        // Arrange
        var day = CalendarTestFixtures.Utc(2026, 3, 29);
        var rule = CalendarTestFixtures.Prepare(
            CalendarTestFixtures.ClockZone(),
            day,
            new GraphCalendarWindow.LocalBoundaries(
                TimeSpan.FromMinutes(
                    reversed
                        ? 150
                        : 130),
                TimeSpan.FromMinutes(
                    reversed
                        ? 195
                        : 160),
                0),
            gap: reversed
                ? GraphClockGap.ShiftForward
                : GraphClockGap.FirstValidAfter,
            generated: policy,
            bounds: new GraphRecurrenceBounds(1, null, null));

        var source = ConstantCalendar(rule, 0);
        GraphJourneyResult<string, string, int>? result = null;

        // Act
        var error = await Record.ExceptionAsync(async () =>
            result = await Execute(
                source,
                Exact(
                    day.AddHours(1)
                        .Ticks),
                cancellationToken: TestContext.Current.CancellationToken));

        // Assert
        Assert.Equal(0, source.LastExecution!.RetainedRecords);

        if (policy is GraphGeneratedWindowPolicy.Error)
        {
            Assert.Equal(
                reversed
                    ? GraphRecurrenceFailureReason.ReversedGeneratedWindow
                    : GraphRecurrenceFailureReason.EmptyGeneratedWindow,
                Assert.IsType<GraphRecurrenceException>(error)
                    .Reason);
        }
        else
        {
            Assert.Null(error);
            Assert.False(result?.Exists);
        }
    }

    [Theory]
    [InlineData(GraphEdgeAvailabilityRule.AtDeparture, true)]
    [InlineData(GraphEdgeAvailabilityRule.Throughout, false)]
    public async Task Execute_Rb019HardAvailability_EndDoesNotBecomeAnArrivalDeadline(
        GraphEdgeAvailabilityRule occupancy,
        bool exists
    )
    {
        // Arrange
        var day = CalendarTestFixtures.Utc(2026, 1, 1);
        var rule = CalendarTestFixtures.Prepare(
            CalendarTestFixtures.UtcZone(),
            day,
            CalendarTestFixtures.Boundaries(9, 0, 11, 0),
            bounds: new GraphRecurrenceBounds(1, null, day.AddHours(10)));

        var source = new GraphJourneyReadSourceFixture<string>(
            [Node("S"), Node("T")],
            [
                new JourneyTestEdge<string>(
                    11,
                    "S",
                    "T",
                    TimeSpan.FromHours(1),
                    Availability: new GraphRecurrenceAvailabilitySource(rule)),
            ]);

        var request = new GraphJourneyRequest(
            day.AddHours(9.5),
            GraphJourneyStartMode.Exact,
            GraphJourneyWaitMode.Allowed,
            GraphJourneyObjective.Any,
            edgeAvailabilityRule: occupancy);

        // Act
        var result = await Execute(
            source,
            request,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(exists, result.Exists);
        Assert.Equal(0, source.LastExecution!.RetainedRecords);

        if (exists)
        {
            Assert.NotNull(result.Journey);
            Assert.Equal(day.AddHours(10.5), result.Journey.ArrivalUtc);
        }
    }
}
