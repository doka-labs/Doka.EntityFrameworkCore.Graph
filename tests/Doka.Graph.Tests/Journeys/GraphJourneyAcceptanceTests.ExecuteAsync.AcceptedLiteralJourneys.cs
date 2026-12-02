namespace Doka.Graph.Tests;

public sealed partial class GraphJourneyAcceptanceTests
{
    /// <summary>Checks the literal assertion and optimum without imposing a canonical tied branch.</summary>
    [Theory]
    [MemberData(nameof(LiteralCases))]
    public async Task ExecuteAsync_AcceptedLiteralJourneys_MatchTheirExactIndependentAnswers(
        string caseId,
        int reductions
    )
    {
        // Arrange
        var data = Literal(caseId);
        var expected = GraphJourneyOracle.Solve(data.Graph, data.Start, data.Target, data.Request);
        var source = GraphJourneyOracle.CreateSource(data.Graph);
        var traversal = Engine(source, (GraphJourneyReduction)reductions);

        // Act
        var actual = await traversal.ExecuteAsync(
            data.Start,
            data.Target,
            data.Request,
            direction: GraphTraversalDirection.Forward,
            options: null,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(data.Exists, expected is not null);
        Assert.Equal(data.Exists, actual.Exists);
        Assert.Equal(
            data.Exists
                ? GraphJourneyOutcome.Found
                : GraphJourneyOutcome.NoRoute,
            actual.Outcome);

        if (expected is null)
        {
            Assert.Null(actual.Journey);
            Assert.False(actual.IsOptimal);
        }
        else
        {
            var journey = Assert.IsType<GraphJourney<string, string, int>>(actual.Journey);
            GraphJourneyWitnessOracle.AssertOptimal(
                data.Graph,
                data.Start,
                data.Target,
                data.Request,
                expected,
                journey);

            if (data.Arrival is { } arrival)
            {
                Assert.Equal(arrival, journey.ArrivalUtc.Ticks);
            }

            if (data.Duration is { } duration)
            {
                Assert.Equal(duration, journey.Duration.Ticks);
            }

            if (data.Hops is { } hops)
            {
                Assert.Equal(hops, journey.Count);
            }

            if (data.First is { } first)
            {
                Assert.Equal(first, journey.FirstDepartureUtc?.Ticks);
            }

            if (data.Waiting is { } waiting)
            {
                Assert.Equal(waiting, journey.TotalWaiting.Ticks);
            }

            if (caseId == "GX-FASTEST")
            {
                Assert.True(journey.FirstDepartureUtc?.Ticks >= 30);
            }

            Assert.True(actual.IsOptimal);
        }

        AssertReleased(source);
    }

    /// <summary>Rejects unequal raw thirds at one departure even though both effective durations ceil to one.</summary>
    [Fact]
    public async Task ExecuteAsync_EqualEffectiveTicks_DoNotHideConflictingRawLiteralContributions()
    {
        // Arrange
        var durations = new JourneyLiteralDurations(
        [
            new GraphDurationContribution(new GraphJourneyTemporalRange(0, 1), new GraphDurationFunction(1, 0, 3), 0),
            new GraphDurationContribution(new GraphJourneyTemporalRange(0, 1), new GraphDurationFunction(2, 0, 3), 0),
        ]);

        var availability = new JourneyLiteralAvailability([new GraphJourneyTemporalRange(0, 1)]);
        var source = new GraphJourneyReadSourceFixture<string>(
            [Node("A"), Node("B")],
            [new JourneyTestEdge<string>(11, "A", "B", DurationSource: durations, Availability: availability)]);

        var traversal = Engine(source);
        var request = CreateRequest();

        // Act
        var error = await Record.ExceptionAsync(async () => await traversal.ExecuteAsync(
            "A",
            "B",
            request,
            direction: GraphTraversalDirection.Forward,
            options: null,
            cancellationToken: TestContext.Current.CancellationToken));

        // Assert
        var conflict = Assert.IsType<GraphDurationException>(error);
        Assert.Equal(GraphDurationFailureReason.ConflictingSections, conflict.DurationReason);
        Assert.Equal(GraphErrorCode.InvalidData, conflict.Code);
        Assert.True(durations.OpenCalls > 0);
        Assert.Equal(0, durations.LiveCursors);
        Assert.Equal(0, availability.LiveCursors);
        AssertReleased(source);
    }

    /// <summary>Accepts different raw functions that agree at the only available departure tick.</summary>
    [Fact]
    public async Task ExecuteAsync_RawLiteralFunctions_CanAgreeOnlyOnTheSingleAvailableTick()
    {
        // Arrange
        var durations = new JourneyLiteralDurations(
        [
            new GraphDurationContribution(new GraphJourneyTemporalRange(0, 1), new GraphDurationFunction(1, 0, 1), 0),
            new GraphDurationContribution(new GraphJourneyTemporalRange(0, 1), new GraphDurationFunction(1, 1, 1), 0),
        ]);

        var availability = new JourneyLiteralAvailability([new GraphJourneyTemporalRange(0, 1)]);
        var source = new GraphJourneyReadSourceFixture<string>(
            [Node("A"), Node("B")],
            [new JourneyTestEdge<string>(11, "A", "B", DurationSource: durations, Availability: availability)]);

        var graph = CreateGraph(
            ["A", "B"],
            new JourneyOracleEdge(
                11,
                "A",
                "B",
                [new JourneyOracleWindow(0, 1)],
                [
                    new JourneyOracleSection(new JourneyOracleWindow(0, 1), 1, 0, 1),
                    new JourneyOracleSection(new JourneyOracleWindow(0, 1), 1, 1, 1),
                ]));

        var traversal = Engine(source);
        var request = CreateRequest();

        // Act
        var actual = await traversal.ExecuteAsync(
            "A",
            "B",
            request,
            direction: GraphTraversalDirection.Forward,
            options: null,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.True(actual.Exists);
        var journey = Assert.IsType<GraphJourney<string, string, int>>(actual.Journey);
        GraphJourneyWitnessOracle.AssertValid(graph, "A", "B", request, journey);
        Assert.Single(journey);
        Assert.Equal(1, journey.ArrivalUtc.Ticks);
        Assert.Equal(1, journey.Duration.Ticks);
        Assert.True(durations.OpenCalls > 0);
        Assert.Equal(0, durations.LiveCursors);
        Assert.Equal(0, availability.LiveCursors);
        AssertReleased(source);
    }

    /// <summary>Checks both constant-source families without requiring a duration property on a host entity.</summary>
    [Theory]
    [InlineData("GX-DURATION-SOURCES-CONSTANT", true, 6)]
    [InlineData("GX-DURATION-SOURCES-FIXED", false, 5)]
    public async Task ExecuteAsync_SharedAndPerOriginalConstants_UseTheirExplicitProjectedValues(
        string caseId,
        bool shared,
        long elapsed
    )
    {
        // Arrange
        _output.WriteLine($"Contract {caseId}; shared constant: {shared}.");
        var common = TimeSpan.FromTicks(3);
        var source = new GraphJourneyReadSourceFixture<string>(
            [Node("A"), Node("B"), Node("C")],
            [
                new JourneyTestEdge<string>(
                    11,
                    "A",
                    "B",
                    shared
                        ? common
                        : TimeSpan.FromTicks(2)),
                new JourneyTestEdge<string>(
                    12,
                    "B",
                    "C",
                    shared
                        ? common
                        : TimeSpan.FromTicks(3)),
            ]);

        var request = CreateRequest(start: Origin, arrival: Origin + 10, wait: GraphJourneyWaitMode.Forbidden);
        var traversal = Engine(source);

        // Act
        var actual = await traversal.ExecuteAsync(
            "A",
            "C",
            request,
            direction: GraphTraversalDirection.Forward,
            options: null,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.True(actual.Exists);
        var journey = Assert.IsType<GraphJourney<string, string, int>>(actual.Journey);
        Assert.Equal(Origin + elapsed, journey.ArrivalUtc.Ticks);
        Assert.Equal(elapsed, journey.Duration.Ticks);
        Assert.Equal(2, journey.Count);

        // WHY: Required operands are inspected once; intermediate target facts arrive in their edge projection.
        Assert.Equal(2, source.JourneyInspectCalls);
        AssertReleased(source);
    }

    /// <summary>Checks GA-102P/N with the recurrence selector and independent node restrictions.</summary>
    [Theory]
    [InlineData("GA-102P", 0, true)]
    [InlineData("GA-102N", 10, false)]
    public async Task ExecuteAsync_RecurringAvailabilityAndNodeConditions_AreBothApplied(
        string caseId,
        long start,
        bool exists
    )
    {
        // Arrange
        _output.WriteLine($"Contract {caseId}; reference tick {start}.");
        var rule = GraphRecurrencePreparation.Prepare(
            new GraphRecurrence.UtcPeriodic(
                new GraphTimeWindow(Utc(0), Utc(20)),
                TimeSpan.FromTicks(40),
                new GraphRecurrenceBounds(2, null, null)));

        var availability = new GraphRecurrenceAvailabilitySource(rule);
        var nodeAvailability = new JourneyLiteralAvailability(
        [
            new GraphJourneyTemporalRange(null, 10), new GraphJourneyTemporalRange(15, null),
        ]);

        var source = new GraphJourneyReadSourceFixture<string>(
            [Node("A"), Node("B", nodeAvailability)],
            [new JourneyTestEdge<string>(11, "A", "B", TimeSpan.FromTicks(1), Availability: availability)]);

        var request = CreateRequest(start: start);
        var traversal = Engine(source);

        // Act
        var actual = await traversal.ExecuteAsync(
            "A",
            "B",
            request,
            direction: GraphTraversalDirection.Forward,
            options: null,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(exists, actual.Exists);

        if (exists)
        {
            var journey = Assert.IsType<GraphJourney<string, string, int>>(actual.Journey);
            Assert.Equal(1, journey.ArrivalUtc.Ticks);
            Assert.Equal(1, journey.Duration.Ticks);
        }
        else
        {
            Assert.Null(actual.Journey);
        }

        Assert.Equal(0, nodeAvailability.LiveCursors);
        AssertReleased(source);
    }

    /// <summary>Checks GX-NO-HIDDEN-HORIZON with genuinely unbounded sources and neither request deadline.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(15)]
    public async Task ExecuteAsync_AClosedConstantRelation_NeedsNoImplicitPlanningDeadline(
        int reductions
    )
    {
        // Arrange
        var source = new GraphJourneyReadSourceFixture<string>(
            [Node("A"), Node("B")],
            [new JourneyTestEdge<string>(11, "A", "B", TimeSpan.FromTicks(5))]);

        var request = CreateRequest(start: Origin);
        var traversal = Engine(source, (GraphJourneyReduction)reductions);

        // Act
        var actual = await traversal.ExecuteAsync(
            "A",
            "B",
            request,
            direction: GraphTraversalDirection.Forward,
            options: null,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Null(request.LatestArrivalUtc);
        Assert.Null(request.LatestFirstDepartureUtc);
        Assert.True(actual.Exists);
        var journey = Assert.IsType<GraphJourney<string, string, int>>(actual.Journey);
        Assert.Equal(Origin + 5, journey.ArrivalUtc.Ticks);
        Assert.Equal(5, journey.Duration.Ticks);
        Assert.Single(journey);
        AssertReleased(source);
    }

    /// <summary>Checks GX-SELF-MISSING before a zero-edge shortcut can create a false success.</summary>
    [Fact]
    public async Task ExecuteAsync_AMissingSelfOperand_IsAReferenceError()
    {
        // Arrange
        var source = new GraphJourneyReadSourceFixture<string>([], []);
        var traversal = Engine(source);
        var request = CreateRequest();

        // Act
        var error = await Record.ExceptionAsync(async () =>
            await traversal.ExecuteAsync(
                "Z",
                "Z",
                request,
                direction: GraphTraversalDirection.Forward,
                options: null,
                cancellationToken: TestContext.Current.CancellationToken));

        // Assert
        Assert.Equal(
            GraphReferenceRole.Node,
            Assert.IsType<GraphReferenceException>(error)
                .Role);

        Assert.Equal(0, source.JourneyOpenCalls);
        AssertReleased(source);
    }

    /// <summary>Checks GX-SELF-CONTEXT with separate core bindings sharing one scalar node spelling.</summary>
    [Fact]
    public async Task ExecuteAsync_ANodeExistingInAnotherBinding_CannotSatisfyTheBoundSelfQuery()
    {
        // Arrange
        var bound = new GraphJourneyReadSourceFixture<string>([], []);
        var other = new GraphJourneyReadSourceFixture<string>([Node("A")], []);
        var boundTraversal = Engine(new ScopedSource("G", bound));
        var otherTraversal = Engine(new ScopedSource("G2", other));
        var request = CreateRequest();

        // Act
        var control = await otherTraversal.ExecuteAsync(
            "A",
            "A",
            request,
            direction: GraphTraversalDirection.Forward,
            options: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var error = await Record.ExceptionAsync(async () => await boundTraversal.ExecuteAsync(
            "A",
            "A",
            request,
            direction: GraphTraversalDirection.Forward,
            options: null,
            cancellationToken: TestContext.Current.CancellationToken));

        // Assert
        Assert.True(control.Exists);
        Assert.Equal(
            "G2",
            Assert.IsType<GraphJourney<string, string, int>>(control.Journey)
                .Start.Graph.Key);

        Assert.Equal(
            GraphReferenceRole.Node,
            Assert.IsType<GraphReferenceException>(error)
                .Role);

        AssertReleased(bound);
        AssertReleased(other);
    }
}
