namespace Doka.Graph.Tests;

public sealed partial class GraphJourneyCalendarTests
{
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
}
