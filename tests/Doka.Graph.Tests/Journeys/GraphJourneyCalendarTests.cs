namespace Doka.Graph.Tests;

public sealed class GraphJourneyCalendarTests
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
    public async Task ExecuteAsync_InfiniteIdenticalRawContributions_CloseAnalyticallyInTheRealJourneyConsumer()
    {
        // Arrange
        var rule = GraphDurationContributionTests.Rule(null, 0, 1);
        var template = GraphDurationContributionTests.Template(
            new GraphDurationSection.Constant(new GraphTimeWindow(null, Utc(0)), TimeSpan.FromTicks(7)));

        var source = Source(
            new GraphRecurringDurationSource(template, rule),
            new GraphRecurrenceAvailabilitySource(rule));

        // Act
        var result = await new GraphJourneyTraversal<string, string, int>(source).ExecuteAsync(
            "S",
            "T",
            Exact(0),
            options: new GraphQueryOptions
            {
                MaxExaminedTransitions = 1,
                MaxRetainedSearchStates = 128,
            },
            direction: GraphTraversalDirection.Forward,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.NotNull(result.Journey);
        Assert.Equal(7, result.Journey.Duration.Ticks);
        Assert.Equal(1, source.LastExecution!.ExaminedTransitions);
        Assert.Equal(0, source.LastExecution.RetainedRecords);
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

    [Theory]
    [InlineData(GraphMissingDay.Skip, false)]
    [InlineData(GraphMissingDay.LastDay, true)]
    [InlineData(GraphMissingDay.Error, false)]
    public async Task Execute_MissingDayPolicy_IsConsumedByTheActualJourneySource(
        GraphMissingDay policy,
        bool exists
    )
    {
        // Arrange
        var anchor = CalendarTestFixtures.Utc(2026, 1, 1);
        var date = CalendarTestFixtures.Utc(2026, 2, 28, 9);
        var rule = CalendarTestFixtures.Prepare(
            CalendarTestFixtures.UtcZone(),
            anchor,
            CalendarTestFixtures.Boundaries(9, 0, 10, 0),
            new GraphCalendarPattern.Monthly(1, 31, policy));

        var source = ConstantCalendar(rule, 1);
        GraphJourneyResult<string, string, int>? result = null;

        // Act
        var error = await Record.ExceptionAsync(async () => result = await Execute(
            source,
            Exact(date.Ticks),
            cancellationToken: TestContext.Current.CancellationToken));

        // Assert
        Assert.Equal(0, source.LastExecution!.RetainedRecords);

        if (policy is GraphMissingDay.Error)
        {
            Assert.Equal(
                GraphRecurrenceFailureReason.MissingCalendarDay,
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
    [InlineData(4, true)]
    [InlineData(8, false)]
    public async Task Execute_CountAndHard_EndDoNotRefillAnExceptionRemovedOccurrence(
        long departure,
        bool exists
    )
    {
        // Arrange
        var rule = GraphDurationContributionTests.Rule(0, 2, 4, 2, 4, 5);
        var cuts = new JourneyLiteralAvailability([new GraphJourneyTemporalRange(0, 2)]);
        var template = GraphDurationContributionTests.Template(
            new GraphDurationSection.Constant(new GraphTimeWindow(Utc(0), Utc(2)), TimeSpan.FromTicks(1)));

        var source = Source(
            new GraphRecurringDurationSource(template, rule, cuts),
            new GraphRecurrenceAvailabilitySource(rule, cuts));

        // Act
        var result = await Execute(
            source,
            Exact(departure),
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(exists, result.Exists);
        Assert.Equal(0, source.LastExecution!.RetainedRecords);

        if (exists)
        {
            Assert.NotNull(result.Journey);
            Assert.Equal(5, result.Journey.ArrivalUtc.Ticks);
        }
    }

    [Fact]
    public async Task Execute_ActualRecurringNodeAndDurationSources_ReopenInReverseAbsoluteOrder()
    {
        // Arrange
        var rule = GraphDurationContributionTests.Rule(3, 4, 102, 2);
        var nodeAvailability = new AvailabilityRecorder(
            new GraphRecurrenceAvailabilitySource(
                GraphDurationContributionTests.Rule(2, 7, 99, 2)));

        var durations = new DurationRecorder(
            new GraphRecurringDurationSource(
                GraphDurationContributionTests.Template(
                    new GraphDurationSection.Constant(
                        new GraphTimeWindow(Utc(3), Utc(4)),
                        TimeSpan.Zero)),
                rule));

        var source = new GraphJourneyReadSourceFixture<string>(
            [
                Node("S"),
                GraphJourneyReadSourceFixture<string>.Node("V", nodeAvailability), Node("T"),
            ],
            [
                new JourneyTestEdge<string>(
                    11,
                    "S",
                    "V",
                    TimeSpan.FromTicks(2),
                    Availability: new JourneyLiteralAvailability([new GraphJourneyTemporalRange(0, 1)])),
                new JourneyTestEdge<string>(
                    12,
                    "S",
                    "V",
                    TimeSpan.FromTicks(1),
                    Availability: new JourneyLiteralAvailability([new GraphJourneyTemporalRange(100, 101)])),
                new JourneyTestEdge<string>(
                    13,
                    "V",
                    "T",
                    DurationSource: durations,
                    Availability: new GraphRecurrenceAvailabilitySource(rule)),
            ],
            new GraphRules(GraphKind.Directed, isMultigraph: true));

        var request = new GraphJourneyRequest(
            Utc(0),
            GraphJourneyStartMode.AtOrAfter,
            GraphJourneyWaitMode.Allowed,
            GraphJourneyObjective.Fastest);

        // WHY: The same node source also validates narrow target-arrival demands before either visit.
        // Complete visit domains identify the independent reverse-order rereads without conflating those roles.
        var laterVisit = new GraphTickRange(101, GraphTickRange.MaximumExclusive);
        var earlierVisit = new GraphTickRange(2, GraphTickRange.MaximumExclusive);

        // Act
        var result = await Execute(
            source,
            request,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.NotNull(result.Journey);
        Assert.Equal(3, result.Journey.Duration.Ticks);
        Assert.Equal(3, result.Journey.ArrivalUtc.Ticks);
        Assert.True(
            nodeAvailability.Demands.IndexOf(laterVisit) >= 0,
            "Node demands: "
            + FormatDemands(nodeAvailability.Demands)
            + "; duration demands: "
            + FormatDemands(durations.Demands));

        Assert.True(
            nodeAvailability.Demands.IndexOf(earlierVisit) > nodeAvailability.Demands.IndexOf(laterVisit),
            "Node demands: "
            + FormatDemands(nodeAvailability.Demands)
            + "; duration demands: "
            + FormatDemands(durations.Demands));

        Assert.True(
            durations.Demands.IndexOf(laterVisit) >= 0,
            "Node demands: "
            + FormatDemands(nodeAvailability.Demands)
            + "; duration demands: "
            + FormatDemands(durations.Demands));

        Assert.True(
            durations.Demands.IndexOf(earlierVisit) > durations.Demands.IndexOf(laterVisit),
            "Node demands: "
            + FormatDemands(nodeAvailability.Demands)
            + "; duration demands: "
            + FormatDemands(durations.Demands));

        Assert.Equal(0, source.LastExecution!.RetainedRecords);
    }

    [Fact]
    public async Task ExecuteAsync_AClosedConstantLowerBound_ProvesTheFirstCalendarWitnessWithoutReadingAllFutureDates()
    {
        // Arrange
        var day = CalendarTestFixtures.Utc(2026, 1, 1);
        var rule = CalendarTestFixtures.Prepare(
            CalendarTestFixtures.UtcZone(),
            day,
            CalendarTestFixtures.Boundaries(9, 0, 10, 0),
            bounds: new GraphRecurrenceBounds(100_000, null, null));

        var source = ConstantCalendar(rule, 3);
        var diagnostics = new GraphJourneyDiagnostics();
        var request = new GraphJourneyRequest(
            day,
            GraphJourneyStartMode.AtOrAfter,
            GraphJourneyWaitMode.Allowed,
            GraphJourneyObjective.Fastest);

        // Act
        var result = await new GraphJourneyTraversal<string, string, int>(source, diagnostics: diagnostics)
            .ExecuteAsync(
                "S",
                "T",
                request,
                options: new GraphQueryOptions
                {
                    MaxExaminedTransitions = 1,
                    MaxRetainedSearchStates = 1024,
                },
                direction: GraphTraversalDirection.Forward,
                cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.NotNull(result.Journey);
        Assert.Equal(day.AddHours(9), result.Journey.FirstDepartureUtc);
        Assert.Equal(3, result.Journey.Duration.Ticks);
        Assert.Equal(1, source.LastExecution!.ExaminedTransitions);
        Assert.InRange(diagnostics.SourceReads, 1, 4);
        Assert.False(diagnostics.TranslationUsed);
        Assert.Equal(0, source.LastExecution.RetainedRecords);
    }

    [Theory]
    [InlineData(GraphEdgeAvailabilityRule.Throughout, 0, 10, false)]
    [InlineData(GraphEdgeAvailabilityRule.AtDeparture, 0, 10, true)]
    [InlineData(GraphEdgeAvailabilityRule.Throughout, 0, 0, true)]
    [InlineData(GraphEdgeAvailabilityRule.Throughout, 5, 0, false)]
    [InlineData(GraphEdgeAvailabilityRule.Throughout, 6, 10, true)]
    [InlineData(GraphEdgeAvailabilityRule.Throughout, 10, 10, true)]
    public async Task ExecuteAsync_ActualExceptionOutsideTheDepartureDemand_StillConstrainsWholeTraversalOccupancy(
        GraphEdgeAvailabilityRule rule,
        long departure,
        long duration,
        bool exists
    )
    {
        // Arrange
        var recurrence = GraphDurationContributionTests.Rule(0, 20, 100, 1);
        var cuts = new JourneyLiteralAvailability([new GraphJourneyTemporalRange(5, 6)]);
        var availability = new GraphRecurrenceAvailabilitySource(recurrence, cuts);
        var source = new GraphJourneyReadSourceFixture<string>(
            [Node("S"), Node("T")],
            [new JourneyTestEdge<string>(11, "S", "T", TimeSpan.FromTicks(duration), Availability: availability)]);

        var request = new GraphJourneyRequest(
            Utc(departure),
            GraphJourneyStartMode.Exact,
            GraphJourneyWaitMode.Allowed,
            GraphJourneyObjective.EarliestArrival,
            edgeAvailabilityRule: rule);

        // Act
        var result = await new GraphJourneyTraversal<string, string, int>(source).ExecuteAsync(
            "S",
            "T",
            request,
            options: new GraphQueryOptions
            {
                MaxExaminedTransitions = 1,
                MaxRetainedSearchStates = 256,
            },
            direction: GraphTraversalDirection.Forward,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(exists, result.Exists);
        Assert.Equal(
            exists
                ? GraphJourneyOutcome.Found
                : GraphJourneyOutcome.NoRoute,
            result.Outcome);

        Assert.Equal(1, source.LastExecution!.ExaminedTransitions);
        Assert.Equal(0, source.LastExecution.RetainedRecords);
        Assert.Equal(0, source.LiveJourneyCursors);

        if (exists)
        {
            Assert.NotNull(result.Journey);
            Assert.Equal(departure + duration, result.Journey.ArrivalUtc.Ticks);
        }
    }

    [Fact]
    public async Task
        ExecuteAsync_TouchingOriginalWindows_ExtendAnOccupancyProofWithoutDuplicatingItsExaminationCredit()
    {
        // Arrange
        var recurrence = GraphDurationContributionTests.Rule(0, 5, 5, 2);
        var availability = new AvailabilityRecorder(new GraphRecurrenceAvailabilitySource(recurrence));
        var source = new GraphJourneyReadSourceFixture<string>(
            [Node("S"), Node("T")],
            [new JourneyTestEdge<string>(11, "S", "T", TimeSpan.FromTicks(10), Availability: availability)]);

        var request = new GraphJourneyRequest(
            Utc(0),
            GraphJourneyStartMode.Exact,
            GraphJourneyWaitMode.Allowed,
            GraphJourneyObjective.EarliestArrival,
            edgeAvailabilityRule: GraphEdgeAvailabilityRule.Throughout);

        // Act
        var result = await new GraphJourneyTraversal<string, string, int>(source).ExecuteAsync(
            "S",
            "T",
            request,
            options: new GraphQueryOptions
            {
                MaxExaminedTransitions = 1,
                MaxRetainedSearchStates = 256,
            },
            direction: GraphTraversalDirection.Forward,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.NotNull(result.Journey);
        Assert.Equal(10, result.Journey.ArrivalUtc.Ticks);
        Assert.Equal(new GraphTickRange(0, 1), availability.Demands[0]);
        Assert.Contains(new GraphTickRange(0, 10), availability.Demands);
        Assert.Equal(1, source.LastExecution!.ExaminedTransitions);
        Assert.Equal(0, source.LastExecution.RetainedRecords);
    }

    [Theory]
    [InlineData((int)GraphJourneyReduction.R2)]
    [InlineData((int)GraphJourneyReduction.All)]
    public async Task ExecuteAsync_AFormerNarrowTargetProof_CannotCertifyImitationAcrossALaterException(
        int reductionValue
    )
    {
        // Arrange
        var reductions = (GraphJourneyReduction)reductionValue;
        var recurrence = GraphDurationContributionTests.Rule(0, 20, 100, 1);
        var availability = new GraphRecurrenceAvailabilitySource(
            recurrence,
            new JourneyLiteralAvailability([new GraphJourneyTemporalRange(5, 6)]));

        var source = new GraphJourneyReadSourceFixture<string>(
            [
                Node("S"),
                GraphJourneyReadSourceFixture<string>.Node("V", availability), Node("T"),
            ],
            [
                new JourneyTestEdge<string>(11, "S", "V", TimeSpan.FromTicks(1)),
                new JourneyTestEdge<string>(12, "S", "V", TimeSpan.FromTicks(10)),
                new JourneyTestEdge<string>(
                    13,
                    "V",
                    "T",
                    TimeSpan.Zero,
                    Availability: new JourneyLiteralAvailability([new GraphJourneyTemporalRange(10, 11)])),
            ],
            new GraphRules(GraphKind.Directed, isMultigraph: true));

        var request = Exact(0);

        // Act
        var result = await new GraphJourneyTraversal<string, string, int>(source, reductions: reductions)
            .ExecuteAsync(
                "S",
                "T",
                request,
                options: new GraphQueryOptions
                {
                    MaxExaminedTransitions = 32,
                    MaxRetainedSearchStates = 512,
                },
                direction: GraphTraversalDirection.Forward,
                cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.NotNull(result.Journey);
        Assert.Equal(10, result.Journey.ArrivalUtc.Ticks);
        Assert.Equal(2, result.Journey.Count);
        Assert.Equal(12, result.Journey[0].Edge.Key);
        Assert.Equal(13, result.Journey[1].Edge.Key);
        Assert.Equal(0, source.LastExecution!.RetainedRecords);
        Assert.Equal(0, source.LiveJourneyCursors);
    }

    [Fact]
    public async Task ExecuteAsync_ADecreasingArrivalImage_UsesItsActualOccupancyProofBeforeSelectingTheInteriorFamily()
    {
        // Arrange
        var recurrence = GraphDurationContributionTests.Rule(0, 20, 100, 1);
        var availability = new GraphRecurrenceAvailabilitySource(
            recurrence,
            new JourneyLiteralAvailability([new GraphJourneyTemporalRange(5, 6)]));

        var duration = new JourneyLiteralDurations(
        [
            new GraphDurationContribution(
                new GraphJourneyTemporalRange(0, 10),
                new GraphDurationFunction(20, -2, 1),
                0),
        ]);

        var source = Source(duration, availability);
        var request = new GraphJourneyRequest(
            Utc(0),
            GraphJourneyStartMode.AtOrAfter,
            GraphJourneyWaitMode.Allowed,
            GraphJourneyObjective.EarliestArrival,
            latestFirstDeparture: Utc(9),
            edgeAvailabilityRule: GraphEdgeAvailabilityRule.Throughout);

        // Act
        var result = await new GraphJourneyTraversal<string, string, int>(source).ExecuteAsync(
            "S",
            "T",
            request,
            options: new GraphQueryOptions
            {
                MaxExaminedTransitions = 8,
                MaxRetainedSearchStates = 256,
            },
            direction: GraphTraversalDirection.Forward,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.NotNull(result.Journey);
        Assert.Equal(9, result.Journey.FirstDepartureUtc?.Ticks);
        Assert.Equal(11, result.Journey.ArrivalUtc.Ticks);
        Assert.Equal(2, result.Journey.Duration.Ticks);
        Assert.Equal(0, source.LastExecution!.RetainedRecords);
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(2, true)]
    public async Task Execute_NodeMaximum_StayAloneBoundsWaitingAtAnIntermediateVisit(
        long maximumStay,
        bool exists
    )
    {
        // Arrange
        var source = new GraphJourneyReadSourceFixture<string>(
            [
                Node("S"),
                GraphJourneyReadSourceFixture<string>.Node("V", maximumStay: TimeSpan.FromTicks(maximumStay)),
                Node("T"),
            ],
            [
                new JourneyTestEdge<string>(11, "S", "V", TimeSpan.Zero),
                new JourneyTestEdge<string>(
                    12,
                    "V",
                    "T",
                    TimeSpan.Zero,
                    Availability: new JourneyLiteralAvailability([new GraphJourneyTemporalRange(2, 3)])),
            ]);

        var request = Exact(0);

        // Act
        var result = await Execute(
            source,
            request,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Null(request.MaximumWaitPerVisit);
        Assert.Null(request.MaximumTotalWait);
        Assert.Equal(exists, result.Exists);
        Assert.Equal(0, source.LastExecution!.RetainedRecords);
        Assert.Equal(0, source.LiveJourneyCursors);

        if (exists)
        {
            Assert.NotNull(result.Journey);
            Assert.Equal(2, result.Journey.ArrivalUtc.Ticks);
            Assert.Equal(2, result.Journey.TotalWaiting.Ticks);
            Assert.Equal(2, result.Journey.Count);
            Assert.Equal(11, result.Journey[0].Edge.Key);
            Assert.Equal(12, result.Journey[1].Edge.Key);
        }
        else
        {
            Assert.Equal(GraphJourneyOutcome.NoRoute, result.Outcome);
            Assert.Null(result.Journey);
        }
    }

    private static string FormatDemands(
        List<GraphTickRange> demands
    )
    {
        var output = new StringBuilder();

        for (var index = 0; index < demands.Count; index++)
        {
            if (index > 0)
            {
                output.Append(", ");
            }

            output
                .Append('[')
                .Append(demands[index].StartInclusive)
                .Append(',')
                .Append(demands[index].EndExclusive)
                .Append(')');
        }

        return output.ToString();
    }

    private static GraphJourneyReadSourceFixture<string> ConstantCalendar(
        PreparedCalendarRecurrence rule,
        long duration
    ) => new(
        [Node("S"), Node("T")],
        [
            new JourneyTestEdge<string>(
                11,
                "S",
                "T",
                TimeSpan.FromTicks(duration),
                Availability: new GraphRecurrenceAvailabilitySource(rule)),
        ]);

    private static GraphJourneyReadSourceFixture<string> Source(
        IGraphDurationContributionSource duration,
        IGraphJourneyAvailabilitySource availability
    ) => new(
        [Node("S"), Node("T")],
        [new JourneyTestEdge<string>(11, "S", "T", DurationSource: duration, Availability: availability)]);

    private static GraphJourneyNodeFacts<string> Node(
        string key
    ) => GraphJourneyReadSourceFixture<string>.Node(key);

    private static GraphJourneyRequest Exact(
        long reference
    ) => new(
        Utc(reference),
        GraphJourneyStartMode.Exact,
        GraphJourneyWaitMode.Allowed,
        GraphJourneyObjective.EarliestArrival);

    private static async Task<GraphJourneyResult<string, string, int>> Execute(
        GraphJourneyReadSourceFixture<string> source,
        GraphJourneyRequest request,
        CancellationToken cancellationToken
    ) => await new GraphJourneyTraversal<string, string, int>(source).ExecuteAsync(
        "S",
        "T",
        request,
        options: new GraphQueryOptions { MaxRetainedSearchStates = 10_000 },
        direction: GraphTraversalDirection.Forward,
        cancellationToken: cancellationToken);

    private static DateTime Utc(
        long ticks
    ) => new(ticks, DateTimeKind.Utc);

    private sealed class AvailabilityRecorder : IGraphJourneyAvailabilitySource
    {
        private readonly IGraphJourneyAvailabilitySource _inner;

        public AvailabilityRecorder(
            IGraphJourneyAvailabilitySource inner
        )
        {
            _inner = inner;
        }

        internal List<GraphTickRange> Demands { get; } = [];

        public bool IsUnbounded => _inner.IsUnbounded;

        public ValueTask<IGraphJourneyAvailabilityCursor> OpenAsync(
            GraphTickRange demand,
            GraphExecutionScope execution,
            CancellationToken cancellationToken
        )
        {
            Demands.Add(demand);

            return _inner.OpenAsync(demand, execution, cancellationToken);
        }
    }

    private sealed class DurationRecorder : IGraphDurationContributionSource
    {
        private readonly IGraphDurationContributionSource _inner;

        public DurationRecorder(
            IGraphDurationContributionSource inner
        )
        {
            _inner = inner;
        }

        internal List<GraphTickRange> Demands { get; } = [];

        public ValueTask<IGraphDurationContributionCursor> OpenAsync(
            GraphTickRange demand,
            GraphExecutionScope execution,
            CancellationToken cancellationToken
        )
        {
            Demands.Add(demand);

            return _inner.OpenAsync(demand, execution, cancellationToken);
        }
    }
}
