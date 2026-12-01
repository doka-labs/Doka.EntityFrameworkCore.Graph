namespace Doka.Graph.Tests;

public sealed partial class GraphJourneyCalendarTests
{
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
}
