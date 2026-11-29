namespace Doka.Graph.Tests;

/// <summary>Exercises accepted core Journey contracts through terminals and independent literal answers.</summary>
public sealed class GraphJourneyAcceptanceTests
{
    private const long Origin = 1000;

    // WHY: Observe real ownership and work without adding an elapsed-time limit or a planning horizon.
    private static readonly GraphQueryOptions s_observed = new()
    {
        MaxExaminedTransitions = long.MaxValue,
        MaxRetainedSearchStates = long.MaxValue,
    };

    private static readonly string[] s_literalIds =
    [
        "GA-011P", "GA-011N", "GA-015P", "GA-015N", "GA-022P", "GA-022N", "GA-024P", "GA-024N",
        "GA-028P", "GA-030P", "GA-054P", "GA-059P", "GA-066P", "GA-067P", "GA-075P", "GA-091P",
        "GA-091N", "GA-092P", "GA-092N", "GA-112P", "GA-112N", "GA-115P", "GA-119P", "GA-119N",
        "GA-121P", "GA-121N", "GA-124P", "GA-124N", "GX-FASTEST", "GX-STARTONLY", "GX-CONTINUOUS-GAP",
        "GX-ZERO-AT-END", "GX-TICK-ONCE", "GX-FASTEST-TIE", "GX-JOURNEY-FINALTIE", "GX-WAIT-STOP-FAIL",
        "GX-WAIT-TOTAL-EQ", "GX-WAIT-VISIT", "GX-WAIT-TOTAL-NORESET", "GX-DEPART-DEADLINE-FAIL",
        "GX-ARRIVAL-DEADLINE-FAIL", "GX-JOURNEY-HOP-DOM", "GX-NONFIFO-NOWAIT",
    ];

    private readonly ITestOutputHelper _output;

    /// <summary>Receives the current test's diagnostic output for accepted contract identifiers.</summary>
    public GraphJourneyAcceptanceTests(
        ITestOutputHelper output
    )
    {
        _output = output;
    }

    /// <summary>Runs every finite literal with conservative and combined-reduction execution.</summary>
    public static TheoryData<string, int> LiteralCases
    {
        get
        {
            var cases = new TheoryData<string, int>();

            foreach (var literalId in s_literalIds)
            {
                cases.Add(literalId, (int)GraphJourneyReduction.None);
                cases.Add(literalId, (int)GraphJourneyReduction.All);
            }

            return cases;
        }
    }

    /// <summary>Exercises complete exact and exploratory answers for every promised terminal objective.</summary>
    public static TheoryData<GraphJourneyObjective, bool, bool> TerminalModes
    {
        get
        {
            var cases = new TheoryData<GraphJourneyObjective, bool, bool>();
            GraphJourneyObjective[] objectives =
            [
                GraphJourneyObjective.Existence, GraphJourneyObjective.Any,
                GraphJourneyObjective.EarliestArrival, GraphJourneyObjective.Fastest,
            ];

            foreach (var objective in objectives)
            {
                cases.Add(objective, false, false);
                cases.Add(objective, false, true);
                cases.Add(objective, true, false);
                cases.Add(objective, true, true);
            }

            return cases;
        }
    }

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

    /// <summary>Separates existence, witnesses, optima, completed negatives and exploratory metadata.</summary>
    [Theory]
    [MemberData(nameof(TerminalModes))]
    public async Task ExploreAsync_EveryTerminalFamily_ReportsTheProofItActuallyCompleted(
        GraphJourneyObjective objective,
        bool connected,
        bool exploratory
    )
    {
        // Arrange
        var graph = CreateGraph(
            ["A", "B"],
            connected
                ? [Edge(11, "A", "B", 1, end: 2)]
                : []);

        var request = CreateRequest(objective: objective, wait: GraphJourneyWaitMode.Forbidden);
        var source = GraphJourneyOracle.CreateSource(graph);
        var traversal = Engine(source);
        GraphJourneyResult<string, string, int>? result;
        GraphJourneyExploration<string, string, int>? exploration = null;

        // Act
        if (exploratory)
        {
            exploration = await traversal.ExploreAsync(
                "A",
                "B",
                request,
                direction: GraphTraversalDirection.Forward,
                options: null,
                cancellationToken: TestContext.Current.CancellationToken);

            result = exploration.Result;
        }
        else
        {
            result = await traversal.ExecuteAsync(
                "A",
                "B",
                request,
                direction: GraphTraversalDirection.Forward,
                options: null,
                cancellationToken: TestContext.Current.CancellationToken);
        }

        // Assert
        Assert.NotNull(result);
        Assert.Equal(objective, result.Objective);
        Assert.Equal(connected, result.Exists);
        Assert.Equal(
            connected && objective is GraphJourneyObjective.EarliestArrival or GraphJourneyObjective.Fastest,
            result.IsOptimal);

        if (connected && objective is not GraphJourneyObjective.Existence)
        {
            var journey = Assert.IsType<GraphJourney<string, string, int>>(result.Journey);
            GraphJourneyWitnessOracle.AssertValid(graph, "A", "B", request, journey);
            Assert.Single(journey);
            Assert.Equal(1, journey.ArrivalUtc.Ticks);
        }
        else
        {
            Assert.Null(result.Journey);
        }

        if (exploration is not null)
        {
            Assert.True(exploration.IsComplete);
            Assert.Equal(GraphStopReason.Completed, exploration.StopReason);
            Assert.Same(result.Journey, exploration.Incumbent);
        }

        AssertReleased(source);
    }

    /// <summary>Preserves optional acquisition stops without fabricating completed negatives or witnesses.</summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task ExploreAsync_ARealZeroBudget_IsAnErrorForExactAndAnUnknownForExploration(
        bool retained,
        bool exploratory
    )
    {
        // Arrange
        var graph = CreateGraph(["A", "B"], Edge(11, "A", "B", 1, end: 2));
        var source = GraphJourneyOracle.CreateSource(graph);
        var traversal = Engine(source);
        var request = CreateRequest(wait: GraphJourneyWaitMode.Forbidden);
        var options = retained
            ? new GraphQueryOptions { MaxRetainedSearchStates = 0 }
            : new GraphQueryOptions { MaxExaminedTransitions = 0 };

        GraphJourneyExploration<string, string, int>? exploration = null;

        // Act
        var error = await Record.ExceptionAsync(async () =>
        {
            if (exploratory)
            {
                exploration = await traversal.ExploreAsync(
                    "A",
                    "B",
                    request,
                    options: options,
                    direction: GraphTraversalDirection.Forward,
                    cancellationToken: TestContext.Current.CancellationToken);
            }
            else
            {
                await traversal.ExecuteAsync(
                    "A",
                    "B",
                    request,
                    options: options,
                    direction: GraphTraversalDirection.Forward,
                    cancellationToken: TestContext.Current.CancellationToken);
            }
        });

        // Assert
        if (exploratory)
        {
            Assert.Null(error);
            Assert.NotNull(exploration);
            Assert.False(exploration.IsComplete);
            Assert.Null(exploration.Result);
            Assert.Null(exploration.Incumbent);
            Assert.Equal(
                retained
                    ? GraphStopReason.RetainedStateLimit
                    : GraphStopReason.TransitionLimit,
                exploration.StopReason);
        }
        else
        {
            Assert.Equal(
                retained
                    ? GraphBudgetKind.RetainedSearchStates
                    : GraphBudgetKind.ExaminedTransitions,
                Assert.IsType<GraphBudgetExceededException>(error)
                    .Budget);
        }

        AssertReleased(source);
    }

    /// <summary>Checks GA-054N, GA-066N, GA-067N and GX-DURATION-MISSING at a real required departure.</summary>
    [Theory]
    [InlineData("GA-054N", "conflict", false)]
    [InlineData("GA-054N", "conflict", true)]
    [InlineData("GA-054N", "missing", false)]
    [InlineData("GA-054N", "missing", true)]
    [InlineData("GA-066N", "negative", false)]
    [InlineData("GA-066N", "negative", true)]
    [InlineData("GA-067N", "fraction", false)]
    [InlineData("GA-067N", "fraction", true)]
    [InlineData("GX-DURATION-MISSING", "missing", false)]
    [InlineData("GX-DURATION-MISSING", "missing", true)]
    public async Task ExploreAsync_MissingAmbiguousAndNegativeDurations_RemainClassifiedErrors(
        string caseId,
        string variant,
        bool exploratory
    )
    {
        // Arrange
        var failureReason = variant switch
        {
            "conflict" => GraphDurationFailureReason.ConflictingSources,
            "missing" => GraphDurationFailureReason.MissingDuration,
            _ => GraphDurationFailureReason.NegativeDuration,
        };

        var raw = new JourneyLiteralDurations(
        [
            new GraphDurationContribution(
                new GraphJourneyTemporalRange(0, 20),
                new GraphDurationFunction(
                    variant == "fraction"
                        ? -1
                        : 1,
                    0,
                    variant == "fraction"
                        ? 2
                        : 1),
                0),
        ]);

        var hasPrefix = caseId == "GA-054N";
        var invalid = new JourneyTestEdge<string>(
            hasPrefix
                ? 12
                : 11,
            hasPrefix
                ? "B"
                : "A",
            hasPrefix
                ? "C"
                : "B",
            variant switch
            {
                "conflict" => TimeSpan.Zero,
                "negative" => TimeSpan.FromTicks(-1),
                _ => null,
            },
            variant is "conflict" or "fraction"
                ? raw
                : null,
            new JourneyLiteralAvailability([new GraphJourneyTemporalRange(0, 20)]));

        var source = hasPrefix
            ? new GraphJourneyReadSourceFixture<string>(
                [Node("A"), Node("B"), Node("C")],
                [new JourneyTestEdge<string>(11, "A", "B", TimeSpan.FromTicks(10)), invalid])
            : new GraphJourneyReadSourceFixture<string>([Node("A"), Node("B")], [invalid]);

        var target = hasPrefix
            ? "C"
            : "B";

        var request = CreateRequest(wait: GraphJourneyWaitMode.Forbidden);
        var traversal = Engine(source);

        // Act
        var error = await Record.ExceptionAsync(async () =>
        {
            if (exploratory)
            {
                await traversal.ExploreAsync(
                    "A",
                    target,
                    request,
                    direction: GraphTraversalDirection.Forward,
                    options: null,
                    cancellationToken: TestContext.Current.CancellationToken);
            }
            else
            {
                await traversal.ExecuteAsync(
                    "A",
                    target,
                    request,
                    direction: GraphTraversalDirection.Forward,
                    options: null,
                    cancellationToken: TestContext.Current.CancellationToken);
            }
        });

        // Assert
        var duration = Assert.IsType<GraphDurationException>(error);
        Assert.Equal(failureReason, duration.DurationReason);
        Assert.Equal(GraphErrorCode.InvalidData, duration.Code);
        Assert.Equal(0, raw.LiveCursors);
        AssertReleased(source);
    }

    /// <summary>Checks unsupported point samples, explicit FIFO and the non-atomic core part of GA-075N.</summary>
    [Theory]
    [InlineData("GA-030N", "samples", GraphDurationFailureReason.InvalidSection)]
    [InlineData("GA-115N", "fifo", GraphDurationFailureReason.NonFifo)]
    [InlineData("GA-075N", "gap", GraphDurationFailureReason.MissingDuration)]
    [InlineData("GA-075N", "overlap", GraphDurationFailureReason.ConflictingSections)]
    public void GraphJourneyAcceptance_ProfileContractValidation_DoesNotInventInterpolationOrRepairInvalidData(
        string caseId,
        string variant,
        GraphDurationFailureReason expected
    )
    {
        // Arrange
        _output.WriteLine($"Contract {caseId}; profile variant {variant}.");

        // WHY: GA-075N's atomic sequencing and GX-PROFILE-ATOMIC require actual mutation integration separately.
        Func<GraphDurationProfile> operation = variant switch
        {
            "samples" => () => GraphDurationProfile.Create(
                [new SamplePoints(new GraphTimeWindow(Utc(0), Utc(20)), [(0, 10), (20, 20)])]),
            "fifo" => () => GraphDurationProfile.Create(
                [
                    new GraphDurationSection.Constant(new GraphTimeWindow(Utc(0), Utc(10)), TimeSpan.FromTicks(20)),
                    new GraphDurationSection.Constant(new GraphTimeWindow(Utc(10), Utc(30)), TimeSpan.FromTicks(1)),
                ],
                requireFifo: true),
            "gap" => () => GraphDurationProfile
                .Create(
                    [new GraphDurationSection.Constant(new GraphTimeWindow(Utc(0), Utc(10)), TimeSpan.FromTicks(1))])
                .RequireCoverage(GraphWindowSet.Create([new GraphTimeWindow(Utc(0), Utc(20))])),
            _ => () => GraphDurationProfile.Create(
            [
                new GraphDurationSection.Constant(new GraphTimeWindow(Utc(0), Utc(10)), TimeSpan.FromTicks(1)),
                new GraphDurationSection.Constant(new GraphTimeWindow(Utc(5), Utc(15)), TimeSpan.FromTicks(2)),
            ]),
        };

        // Act
        var error = Record.Exception(operation);

        // Assert
        Assert.Equal(
            expected,
            Assert.IsType<GraphDurationException>(error)
                .DurationReason);
    }

    /// <summary>Checks GX-PROFILE-EQUAL-OVERLAP with actual profile preparation and a real terminal consumer.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(15)]
    public async Task RequireCoverage_EqualRedundantRawProfileSections_AreValid(
        int reductions
    )
    {
        // Arrange
        var profile = GraphDurationProfile.Create(
        [
            new GraphDurationSection.Constant(new GraphTimeWindow(Utc(0), Utc(20)), TimeSpan.FromTicks(2)),
            new GraphDurationSection.Constant(new GraphTimeWindow(Utc(5), Utc(10)), TimeSpan.FromTicks(2)),
        ]);

        var windows = GraphWindowSet.Create([new GraphTimeWindow(Utc(0), Utc(20))]);
        var duration = new GraphDurationProfileSource(profile);
        var availability = new JourneyLiteralAvailability([new GraphJourneyTemporalRange(0, 20)]);
        var source = new GraphJourneyReadSourceFixture<string>(
            [Node("A"), Node("B")],
            [new JourneyTestEdge<string>(11, "A", "B", DurationSource: duration, Availability: availability)]);

        var traversal = Engine(source, (GraphJourneyReduction)reductions);
        var request = CreateRequest(start: 7);

        // Act
        var qualified = profile.RequireCoverage(windows);
        var actual = await traversal.ExecuteAsync(
            "A",
            "B",
            request,
            direction: GraphTraversalDirection.Forward,
            options: null,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Same(profile, qualified);
        Assert.True(actual.Exists);
        var journey = Assert.IsType<GraphJourney<string, string, int>>(actual.Journey);
        Assert.Equal(9, journey.ArrivalUtc.Ticks);
        Assert.Equal(2, journey.Duration.Ticks);
        Assert.Single(journey);
        Assert.Equal(0, availability.LiveCursors);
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

    /// <summary>Checks GX-FIFO-CONSTANT by requesting the stronger guarantee on a complete constant section.</summary>
    [Fact]
    public void Create_AConstantProfile_CarriesAProvedFifoGuarantee()
    {
        // Arrange
        GraphDurationSection[] sections =
            [new GraphDurationSection.Constant(new GraphTimeWindow(null, null), TimeSpan.FromTicks(5))];

        // Act
        var profile = GraphDurationProfile.Create(sections, requireFifo: true);
        var guaranteed = profile.RequireFifo();
        var actual = profile.GetDuration(Utc(Origin));

        // Assert
        Assert.True(profile.IsFifo);
        Assert.Same(profile, guaranteed);
        Assert.Equal(TimeSpan.FromTicks(5), actual);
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

    /// <summary>Checks GX-SELF-INACTIVE as a completed negative with an existing operand.</summary>
    [Fact]
    public async Task ExecuteAsync_APresentButTemporallyInactiveSelfNode_HasNoZeroEdgeJourney()
    {
        // Arrange
        var windows = new JourneyLiteralAvailability([new GraphJourneyTemporalRange(10, 20)]);
        var source = new GraphJourneyReadSourceFixture<string>([Node("A", windows)], []);
        var traversal = Engine(source);

        // Act
        var actual = await traversal.ExecuteAsync(
            "A",
            "A",
            CreateRequest(),
            direction: GraphTraversalDirection.Forward,
            options: null,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(GraphJourneyOutcome.NoRoute, actual.Outcome);
        Assert.Null(actual.Journey);
        Assert.True(windows.OpenCalls > 0);
        Assert.Equal(0, windows.LiveCursors);
        AssertReleased(source);
    }

    /// <summary>Checks the explicit GA-028N state fixture and both of its continuation decisions.</summary>
    [Fact]
    public void Dominates_ALaterFirstDeparture_DoesNotDominateABetterRemainingTotalWaitBudget()
    {
        // Arrange
        var request = CreateRequest(objective: GraphJourneyObjective.Fastest, total: 5);

        // WHY: Absent node availability proves all native ticks, without treating finite coverage as infinity.
        var proved = new GraphTickRange(0, GraphTickRange.MaximumExclusive);
        var first = new GraphJourneyWitness<string, int>(
            Node("B"),
            10,
            0,
            0,
            1,
            11,
            EdgeKind.Directed,
            false,
            0,
            false,
            proved);

        var second = new GraphJourneyWitness<string, int>(
            Node("B"),
            10,
            5,
            5,
            2,
            12,
            EdgeKind.Directed,
            false,
            10,
            false,
            proved);

        var edge = Facts(13, "D", 0);
        var duration = new GraphDurationContribution(
            new GraphJourneyTemporalRange(15, 16),
            new GraphDurationFunction(0, 0, 1),
            0);

        var unbounded = new GraphJourneyWindowEvidence(new GraphJourneyTemporalRange(null, null), proved);
        var edgeWindow = new GraphJourneyWindowEvidence(
            new GraphJourneyTemporalRange(15, 16),
            new GraphTickRange(15, 16));

        var execution = new GraphExecutionScope(s_observed, TestContext.Current.CancellationToken);

        // Act
        var dominated = GraphJourneyDominance.Dominates(
            in second,
            10,
            0,
            0,
            1,
            request,
            GraphJourneyReduction.All,
            false,
            true);

        execution.AcquireTransition();
        var firstFits = GraphJourneyAdmission.Evaluate(
            in first,
            request,
            in edge,
            in duration,
            unbounded,
            edgeWindow,
            unbounded,
            15,
            out var arrival,
            out var wait);

        execution.AcquireTransition();
        var secondFits = GraphJourneyAdmission.Evaluate(
            in second,
            request,
            in edge,
            in duration,
            unbounded,
            edgeWindow,
            unbounded,
            15,
            out _,
            out _);

        // Assert
        Assert.False(dominated);
        Assert.True(firstFits);
        Assert.False(secondFits);
        Assert.Equal(15, arrival);
        Assert.Equal(5, wait);
        Assert.Equal(2, execution.ExaminedTransitions);
        Assert.Equal(0, execution.RetainedRecords);
    }

    /// <summary>Checks GA-059N through state replacement, surviving parent aliases and timed reconstruction.</summary>
    [Fact]
    public void Initial_AChild_KeepsItsExactOldPredecessorAfterABetterCurrentVersionIsPublished()
    {
        // Arrange
        var request = CreateRequest(wait: GraphJourneyWaitMode.Forbidden);
        var execution = new GraphExecutionScope(s_observed, TestContext.Current.CancellationToken);
        using var state = new GraphJourneyStateStore<string, int>(
            execution,
            StringComparer.Ordinal,
            request,
            GraphJourneyReduction.None,
            false,
            new GraphJourneyDiagnostics());

        var unbounded = new GraphJourneyTemporalRange(null, null);
        var graph = CreateGraph(
            ["A", "X", "B", "D"],
            Edge(10, "A", "X", 0),
            Edge(11, "X", "B", 1),
            Edge(12, "B", "D", 1),
            Edge(13, "A", "B", 1));

        var start = Node("A");
        var aX = Facts(10, "X", 0);
        var xB = Facts(11, "B", 1);
        var bD = Facts(12, "D", 1);
        var aB = Facts(13, "B", 1);

        // Act
        var initial = state.Initial(start);
        var x = state.TryAdd(
            initial,
            in aX,
            0,
            0,
            0,
            0,
            1,
            unbounded);

        var old = state.TryAdd(
            x,
            in xB,
            0,
            1,
            0,
            0,
            2,
            unbounded);

        var child = state.TryAdd(
            old,
            in bD,
            1,
            2,
            0,
            0,
            3,
            unbounded);

        var cleanup = state.CaptureRelease(x, null);
        cleanup = state.CaptureRelease(old, cleanup);
        var replacement = state.TryAdd(
            initial,
            in aB,
            0,
            1,
            0,
            0,
            1,
            unbounded);

        var isOldCurrent = state.IsCurrent(old);
        var oldEdge = state.Borrow(old)
            .Edge;

        // WHY: Five labels survive, including replaced B through its child, alongside three current map entries.
        var beforeOutput = execution.RetainedRecords;
        var journey = GraphJourneyReconstruction.Create(
            new GraphReference<string>("fixture"),
            state,
            child,
            Utc(0),
            execution);

        var outputOverlap = execution.RetainedRecords;
        cleanup = state.CaptureRelease(replacement, cleanup);
        cleanup = state.CaptureRelease(child, cleanup);
        cleanup = state.CaptureRelease(initial, cleanup);

        // WHY: Release search-only state before measuring output-only retained records and separately releasing the
        // result journey charge.
        // ReSharper disable once DisposeOnUsingVariable
        state.Dispose();
        var outputOnly = execution.RetainedRecords;
        execution.Release(journey.Count);

        // Assert
        Assert.Null(cleanup);
        Assert.False(isOldCurrent);
        Assert.Equal(11, oldEdge);
        Assert.Equal(8, beforeOutput);
        Assert.Equal(11, outputOverlap);
        Assert.Equal(3, outputOnly);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.False(state.CleanupFailed);
        GraphJourneyWitnessOracle.AssertValid(graph, "A", "D", request, journey);
        Assert.Equal(3, journey.Count);
        Assert.Equal(10, journey[0].Edge.Key);
        Assert.Equal(11, journey[1].Edge.Key);
        Assert.Equal(12, journey[2].Edge.Key);
    }

    /// <summary>Retains the original read and independent cleanup errors for exact and exploratory terminals.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExploreAsync_SourceAndCleanupFailures_RemainErrorsWithTheirOriginalObjects(
        bool exploratory
    )
    {
        // Arrange
        var primary = new InvalidOperationException("literal source failure");
        var cleanup = new IOException("literal cleanup failure");
        var source = new GraphJourneyReadSourceFixture<string>(
            [Node("A"), Node("B")],
            [new JourneyTestEdge<string>(11, "A", "B", TimeSpan.FromTicks(1))])
        {
            JourneyReadFailure = primary,
            JourneyDisposeFailure = cleanup,
        };

        var traversal = Engine(source);
        var request = CreateRequest();

        // Act
        var error = await Record.ExceptionAsync(async () =>
        {
            if (exploratory)
            {
                await traversal.ExploreAsync(
                    "A",
                    "B",
                    request,
                    direction: GraphTraversalDirection.Forward,
                    options: null,
                    cancellationToken: TestContext.Current.CancellationToken);
            }
            else
            {
                await traversal.ExecuteAsync(
                    "A",
                    "B",
                    request,
                    direction: GraphTraversalDirection.Forward,
                    options: null,
                    cancellationToken: TestContext.Current.CancellationToken);
            }
        });

        // Assert
        var aggregate = Assert.IsType<AggregateException>(error);
        Assert.Collection(
            aggregate.InnerExceptions,
            first => Assert.Same(primary, first),
            second => Assert.Same(cleanup, second));

        AssertReleased(source);
    }

    /// <summary>Preserves cancellation as an error rather than turning it into a successful exploration stop.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExploreAsync_PrecanceledTerminals_PreserveCancellationWithoutOpeningAReader(
        bool exploratory
    )
    {
        // Arrange
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();
        var source = new GraphJourneyReadSourceFixture<string>(
            [Node("A"), Node("B")],
            [new JourneyTestEdge<string>(11, "A", "B", TimeSpan.FromTicks(1))]);

        var traversal = Engine(source);
        var request = CreateRequest();

        // Act
        var error = await Record.ExceptionAsync(async () =>
        {
            if (exploratory)
            {
                await traversal.ExploreAsync(
                    "A",
                    "B",
                    request,
                    direction: GraphTraversalDirection.Forward,
                    options: null,
                    cancellationToken: cancellation.Token);
            }
            else
            {
                await traversal.ExecuteAsync(
                    "A",
                    "B",
                    request,
                    direction: GraphTraversalDirection.Forward,
                    options: null,
                    cancellationToken: cancellation.Token);
            }
        });

        // Assert
        Assert.Equal(
            cancellation.Token,
            Assert.IsType<OperationCanceledException>(error)
                .CancellationToken);

        Assert.Equal(0, source.JourneyOpenCalls);
        Assert.Equal(0, source.LiveJourneyCursors);
        Assert.False(source.ReaderOpen);
    }

    /// <summary>Distinguishes ordinary node exclusion from required population references.</summary>
    [Theory]
    [InlineData("excluded-source", false)]
    [InlineData("excluded-target", false)]
    [InlineData("missing-source", true)]
    [InlineData("missing-target", true)]
    public async Task ExecuteAsync_PopulationReferences_AreNotOrdinaryTraversalFilters(
        string variant,
        bool referenceError
    )
    {
        // Arrange
        GraphJourneyNodeFacts<string>[] nodes = variant switch
        {
            "missing-source" => [Node("B")],
            "missing-target" => [GraphJourneyReadSourceFixture<string>.Node("A", isAdmitted: false)],
            _ =>
            [
                GraphJourneyReadSourceFixture<string>.Node("A", isAdmitted: variant != "excluded-source"),
                GraphJourneyReadSourceFixture<string>.Node("B", isAdmitted: variant != "excluded-target"),
            ],
        };

        var source = new GraphJourneyReadSourceFixture<string>(nodes, []);
        var traversal = Engine(source);
        GraphJourneyResult<string, string, int>? result = null;

        // Act
        var error = await Record.ExceptionAsync(async () => result = await traversal.ExecuteAsync(
            "A",
            "B",
            CreateRequest(),
            direction: GraphTraversalDirection.Forward,
            options: null,
            cancellationToken: TestContext.Current.CancellationToken));

        // Assert
        if (referenceError)
        {
            Assert.Equal(
                GraphReferenceRole.Node,
                Assert.IsType<GraphReferenceException>(error)
                    .Role);
        }
        else
        {
            Assert.Null(error);
            Assert.NotNull(result);
            Assert.Equal(GraphJourneyOutcome.NoRoute, result.Outcome);
        }

        Assert.Equal(0, source.JourneyOpenCalls);
        AssertReleased(source);
    }

    /// <summary>Preserves terminal semantics for directed, undirected, mixed and parallel originals.</summary>
    [Theory]
    [InlineData("directed", false, false)]
    [InlineData("directed", true, true)]
    [InlineData("undirected", false, true)]
    [InlineData("undirected", true, true)]
    [InlineData("mixed", false, true)]
    [InlineData("parallel", false, true)]
    public async Task ExecuteAsync_OriginalGraphKindDirectionAndIdentity_RemainVisibleInTimedWitnesses(
        string variant,
        bool reverse,
        bool exists
    )
    {
        // Arrange
        var directed = Edge(11, "A", "B", 2, end: 10);
        var undirected = Edge(12, "B", "A", 1, end: 10) with { Kind = EdgeKind.Undirected };
        var graph = variant switch
        {
            "undirected" => new JourneyOracleGraph(
                [new JourneyOracleNode("A"), new JourneyOracleNode("B")],
                [undirected with { Key = 11 }],
                GraphKind.Undirected),
            "mixed" => new JourneyOracleGraph(
                [new JourneyOracleNode("A"), new JourneyOracleNode("B")],
                [directed, undirected],
                GraphKind.Mixed),
            "parallel" => CreateGraph(["A", "B"], directed, Edge(12, "A", "B", 1, end: 10)),
            _ => CreateGraph(["A", "B"], directed),
        };

        var source = GraphJourneyOracle.CreateSource(graph);
        var start = variant == "directed"
            ? "B"
            : "A";

        var target = variant == "directed"
            ? "A"
            : "B";

        var direction = reverse
            ? GraphTraversalDirection.Reverse
            : GraphTraversalDirection.Forward;

        var request = CreateRequest(wait: GraphJourneyWaitMode.Forbidden);
        var expected = GraphJourneyOracle.Solve(graph, start, target, request, direction);
        var traversal = Engine(source);

        // Act
        var actual = await traversal.ExecuteAsync(
            start,
            target,
            request,
            direction,
            options: null,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(exists, actual.Exists);

        if (expected is not null)
        {
            var journey = Assert.IsType<GraphJourney<string, string, int>>(actual.Journey);
            GraphJourneyWitnessOracle.AssertOptimal(
                graph,
                start,
                target,
                request,
                expected,
                journey,
                direction);

            Assert.Equal(
                variant is "mixed" or "parallel"
                    ? 12
                    : 11,
                journey[0].Edge.Key);
        }
        else
        {
            Assert.Null(actual.Journey);
        }

        AssertReleased(source);
    }

    /// <summary>Rejects a recognized source edge kind that contradicts the bound graph definition.</summary>
    [Fact]
    public async Task ExecuteAsync_AnOriginalKind_CannotEscapeTheBoundDefinitionRules()
    {
        // Arrange
        var source = new GraphJourneyReadSourceFixture<string>(
            [Node("A"), Node("B")],
            [new JourneyTestEdge<string>(11, "A", "B", TimeSpan.FromTicks(1), Kind: EdgeKind.Undirected)],
            new GraphRules(GraphKind.Directed));

        var traversal = Engine(source);

        // Act
        var error = await Record.ExceptionAsync(async () => await traversal.ExecuteAsync(
            "A",
            "B",
            CreateRequest(),
            direction: GraphTraversalDirection.Forward,
            options: null,
            cancellationToken: TestContext.Current.CancellationToken));

        // Assert
        Assert.Equal(
            GraphErrorCode.InvalidData,
            Assert.IsType<GraphException>(error)
                .Code);

        Assert.Equal(
            "The edge kind is not permitted by the graph definition.",
            Assert.IsType<GraphException>(error)
                .Message);

        Assert.Equal(1, source.LastExecution?.ExaminedTransitions);
        AssertReleased(source);
    }

    private static CaseData Literal(
        string id
    ) => id switch
    {
        "GA-011P" => new CaseData(
            CreateGraph(["A", "B", "C"], Edge(11, "A", "B", 10), Edge(12, "B", "C", 10, start: 20)),
            "C",
            CreateRequest(perVisit: 10, total: 10, arrival: 100),
            true,
            Arrival: 30,
            First: 0,
            Waiting: 10),
        "GA-011N" => new CaseData(WaitingSeries(), "D", CreateRequest(perVisit: 10, total: 19, arrival: 100), false),
        "GA-015P" => new CaseData(
            CreateGraph(["A", "B"], Edge(11, "A", "B", 10, start: 10, end: 40)),
            "B",
            CreateRequest(mode: GraphJourneyStartMode.AtOrAfter),
            true,
            Arrival: 20,
            First: 10,
            Waiting: 0),
        "GA-015N" => new CaseData(
            CreateGraph(["A", "B"], Edge(11, "A", "B", 10, start: 10, end: 40)),
            "B",
            CreateRequest(),
            false),
        "GA-022P" => new CaseData(
            TimeObjectives(),
            "D",
            CreateRequest(mode: GraphJourneyStartMode.AtOrAfter, arrival: 50),
            true,
            Arrival: 20,
            Hops: 2),
        "GA-022N" => new CaseData(
            CreateGraph(
                ["A", "B", "D"],
                Edge(11, "A", "B", 20, end: 1),
                Edge(12, "B", "D", 1, end: 10)),
            "D",
            CreateRequest(),
            false),
        "GA-024P" => new CaseData(HopTies(false), "D", CreateRequest(), true, Arrival: 20, Hops: 1),
        "GA-024N" => new CaseData(HopTies(true), "D", CreateRequest(), true, Arrival: 19, Hops: 3),
        "GA-028P" or "GA-059P" => new CaseData(
            LaterVisit(),
            "D",
            CreateRequest(perVisit: 2, arrival: 20),
            true,
            Arrival: 11,
            Hops: 3),
        "GA-030P" => new CaseData(
            CreateGraph(
                ["A", "B"],
                Affine(
                    11,
                    "A",
                    "B",
                    Origin,
                    Origin + 200,
                    200 - Origin,
                    1,
                    2)),
            "B",
            CreateRequest(start: Origin + 20),
            true,
            Arrival: Origin + 130,
            Duration: 110),
        "GA-054P" => new CaseData(
            CreateGraph(
                ["A", "B", "C"],
                Edge(11, "A", "B", 100, start: Origin, end: Origin + 1001),
                Affine(
                    12,
                    "B",
                    "C",
                    Origin,
                    Origin + 1001,
                    -Origin,
                    1,
                    1)),
            "C",
            CreateRequest(start: Origin, arrival: Origin + 1000),
            true,
            Arrival: Origin + 200),
        "GA-066P" => new CaseData(
            CreateGraph(["A", "B"], Edge(11, "A", "B", 0, end: 10)),
            "B",
            CreateRequest(arrival: 0),
            true,
            Arrival: 0,
            Duration: 0,
            Hops: 1,
            First: 0),
        "GA-067P" => new CaseData(
            CreateGraph(
                ["A", "B", "C"],
                Affine(
                    11,
                    "A",
                    "B",
                    Origin,
                    Origin + 11,
                    1,
                    0,
                    2),
                Affine(
                    12,
                    "B",
                    "C",
                    Origin,
                    Origin + 11,
                    1,
                    0,
                    2)),
            "C",
            CreateRequest(start: Origin, arrival: Origin + 10),
            true,
            Arrival: Origin + 2,
            Duration: 2,
            Hops: 2),
        "GA-075P" => new CaseData(
            CreateGraph(
                ["A", "B"],
                new JourneyOracleEdge(
                    11,
                    "A",
                    "B",
                    [new JourneyOracleWindow(0, 20)],
                    [
                        new JourneyOracleSection(new JourneyOracleWindow(0, 10), 1, 0, 1),
                        new JourneyOracleSection(new JourneyOracleWindow(10, 20), 2, 0, 1),
                    ])),
            "B",
            CreateRequest(start: 10),
            true,
            Arrival: 12,
            Duration: 2),
        "GA-091P" => new CaseData(
            SourceReturn(),
            "D",
            CreateRequest(
                objective: GraphJourneyObjective.Fastest,
                mode: GraphJourneyStartMode.AtOrAfter,
                arrival: 30),
            true,
            Arrival: 25,
            Duration: 5,
            Hops: 1,
            First: 20),
        "GA-091N" => new CaseData(
            SourceReturn(),
            "D",
            CreateRequest(objective: GraphJourneyObjective.Fastest, arrival: 30),
            true,
            Arrival: 25,
            Duration: 25,
            Hops: 3,
            First: 0,
            Waiting: 10),
        "GA-092P" => new CaseData(WaitOnce(), "C", CreateRequest(arrival: 40), true, Arrival: 21, Waiting: 10),
        "GA-092N" => new CaseData(
            WaitOnce(),
            "C",
            CreateRequest(wait: GraphJourneyWaitMode.Forbidden, arrival: 40),
            false),
        "GA-112P" => new CaseData(
            CreateGraph(["A", "B"], Edge(11, "A", "B", 5, start: 10, end: 11)),
            "B",
            CreateRequest(mode: GraphJourneyStartMode.AtOrAfter, latestFirst: 10, arrival: 15),
            true,
            Arrival: 15,
            First: 10),
        "GA-112N" => new CaseData(
            CreateGraph(["A", "B"], Edge(11, "A", "B", 5, start: 10, end: 11)),
            "B",
            CreateRequest(start: 11, mode: GraphJourneyStartMode.AtOrAfter, latestFirst: 10),
            false),
        "GA-115P" => new CaseData(
            NonFifo(false),
            "B",
            CreateRequest(mode: GraphJourneyStartMode.AtOrAfter, arrival: 30),
            true,
            Arrival: 11,
            First: 10),
        "GA-119P" => new CaseData(
            CreateGraph(["A"]),
            "A",
            CreateRequest(
                start: 10,
                objective: GraphJourneyObjective.Fastest,
                latestFirst: 0,
                arrival: 10),
            true,
            Arrival: 10,
            Duration: 0,
            Hops: 0,
            Waiting: 0),
        "GA-119N" => new CaseData(CreateGraph(["A"]), "A", CreateRequest(start: 10, latestFirst: 0, arrival: 9), false),
        "GA-121P" => new CaseData(
            CreateGraph(["A", "B"], Edge(11, "A", "B", 10, end: 10)),
            "B",
            CreateRequest(rule: GraphEdgeAvailabilityRule.Throughout),
            true,
            Arrival: 10),
        "GA-121N" => new CaseData(
            CreateGraph(["A", "B"], Edge(11, "A", "B", 10, end: 10)),
            "B",
            CreateRequest(start: 9, rule: GraphEdgeAvailabilityRule.Throughout),
            false),
        "GA-124P" => new CaseData(
            Repeating(false),
            "D",
            CreateRequest(wait: GraphJourneyWaitMode.Forbidden, arrival: 5),
            true,
            Arrival: 5,
            Hops: 5,
            First: 0),
        "GA-124N" => new CaseData(
            Repeating(true),
            "D",
            CreateRequest(wait: GraphJourneyWaitMode.Forbidden, arrival: 1),
            true,
            Arrival: 1,
            Hops: 1),
        "GX-FASTEST" => new CaseData(
            TimeObjectives(),
            "D",
            CreateRequest(
                objective: GraphJourneyObjective.Fastest,
                mode: GraphJourneyStartMode.AtOrAfter,
                arrival: 50),
            true,
            Duration: 5,
            Hops: 1),
        "GX-STARTONLY" => new CaseData(
            CreateGraph(["A", "B"], Edge(11, "A", "B", 10, end: 10)),
            "B",
            CreateRequest(start: 9, arrival: 30),
            true,
            Arrival: 19,
            First: 9),
        "GX-CONTINUOUS-GAP" => new CaseData(
            CreateGraph(
                ["A", "B"],
                new JourneyOracleEdge(
                    11,
                    "A",
                    "B",
                    [new JourneyOracleWindow(0, 10), new JourneyOracleWindow(20, 30)],
                    [new JourneyOracleSection(new JourneyOracleWindow(0, 30), 30, 0, 1)])),
            "B",
            CreateRequest(arrival: 40, rule: GraphEdgeAvailabilityRule.Throughout),
            false),
        "GX-ZERO-AT-END" => new CaseData(
            CreateGraph(["A", "B"], Edge(11, "A", "B", 0, end: 10)),
            "B",
            CreateRequest(start: 10),
            false),
        "GX-TICK-ONCE" => new CaseData(
            CreateGraph(
                ["A", "B"],
                Affine(
                    11,
                    "A",
                    "B",
                    Origin,
                    Origin + 20,
                    3 - Origin,
                    1,
                    2)),
            "B",
            CreateRequest(start: Origin),
            true,
            Arrival: Origin + 2,
            Duration: 2),
        "GX-FASTEST-TIE" => new CaseData(
            FastestTie(),
            "D",
            CreateRequest(
                objective: GraphJourneyObjective.Fastest,
                mode: GraphJourneyStartMode.AtOrAfter,
                arrival: 20),
            true,
            Duration: 2,
            Hops: 1),
        "GX-JOURNEY-FINALTIE" => new CaseData(FinalTie(), "D", CreateRequest(), true, Arrival: 2, Hops: 2),
        "GX-WAIT-STOP-FAIL" => new CaseData(
            WaitOnce(),
            "C",
            CreateRequest(perVisit: 9, total: 100, arrival: 30),
            false),
        "GX-WAIT-TOTAL-EQ" => new CaseData(
            WaitingSeries(),
            "D",
            CreateRequest(perVisit: 10, total: 20, arrival: 60),
            true,
            Arrival: 50,
            Waiting: 20),
        "GX-WAIT-VISIT" => new CaseData(
            VisitWait(false),
            "D",
            CreateRequest(perVisit: 2, total: 2, arrival: 5),
            true,
            Arrival: 5,
            Duration: 5,
            Hops: 3,
            Waiting: 2),
        "GX-WAIT-TOTAL-NORESET" => new CaseData(
            VisitWait(true),
            "D",
            CreateRequest(perVisit: 2, total: 2, arrival: 10),
            false),
        "GX-DEPART-DEADLINE-FAIL" => new CaseData(
            CreateGraph(["A", "B"], Edge(11, "A", "B", 1, start: 11)),
            "B",
            CreateRequest(mode: GraphJourneyStartMode.AtOrAfter, latestFirst: 10),
            false),
        "GX-ARRIVAL-DEADLINE-FAIL" => new CaseData(
            CreateGraph(["A", "B"], Edge(11, "A", "B", 11)),
            "B",
            CreateRequest(arrival: 10),
            false),
        "GX-JOURNEY-HOP-DOM" => new CaseData(
            CreateGraph(
                ["A", "X", "B", "D"],
                Edge(11, "A", "B", 3),
                Edge(12, "A", "X", 1),
                Edge(13, "X", "B", 1),
                Edge(14, "B", "D", 1, start: 10, end: 11)),
            "D",
            CreateRequest(arrival: 20),
            true,
            Arrival: 11,
            Hops: 2),
        "GX-NONFIFO-NOWAIT" => new CaseData(
            NonFifo(true),
            "D",
            CreateRequest(
                wait: GraphJourneyWaitMode.Forbidden,
                arrival: 30),
            true,
            Arrival: 11,
            Hops: 3),
        _ => throw new ArgumentOutOfRangeException(nameof(id)),
    };

    private static JourneyOracleGraph CreateGraph(
        IReadOnlyList<string> names,
        params JourneyOracleEdge[] edges
    )
    {
        var nodes = new JourneyOracleNode[names.Count];

        for (var index = 0; index < nodes.Length; index++)
        {
            nodes[index] = new JourneyOracleNode(names[index]);
        }

        return new JourneyOracleGraph(nodes, edges);
    }

    /// <summary>The finite endpoints are literal fixture data, not a limit inserted by the search.</summary>
    private static JourneyOracleEdge Edge(
        int key,
        string from,
        string to,
        long duration,
        long start = 0,
        long end = 101
    ) => new(
        key,
        from,
        to,
        [new JourneyOracleWindow(start, end)],
        [new JourneyOracleSection(new JourneyOracleWindow(start, end), duration, 0, 1)]);

    private static JourneyOracleEdge Affine(
        int key,
        string from,
        string to,
        long start,
        long end,
        BigInteger intercept,
        BigInteger slope,
        long denominator
    ) => new(
        key,
        from,
        to,
        [new JourneyOracleWindow(start, end)],
        [new JourneyOracleSection(new JourneyOracleWindow(start, end), intercept, slope, denominator)]);

    private static JourneyOracleGraph WaitingSeries() => CreateGraph(
        ["A", "B", "C", "D"],
        Edge(11, "A", "B", 10),
        Edge(12, "B", "C", 10, start: 20),
        Edge(13, "C", "D", 10, start: 40));

    private static JourneyOracleGraph WaitOnce() => CreateGraph(
        ["A", "B", "C"],
        Edge(11, "A", "B", 10),
        Edge(12, "B", "C", 1, start: 20, end: 30));

    private static JourneyOracleGraph TimeObjectives() => CreateGraph(
        ["A", "B", "D"],
        Edge(11, "A", "B", 10, end: 51),
        Edge(12, "B", "D", 10, end: 51),
        Edge(13, "A", "D", 5, start: 30, end: 51));

    private static JourneyOracleGraph HopTies(
        bool betterPrimary
    ) => betterPrimary
        ? CreateGraph(
            ["A", "B", "C", "E", "D"],
            Edge(11, "A", "D", 20),
            Edge(12, "A", "B", 10),
            Edge(13, "B", "D", 10),
            Edge(14, "A", "C", 6),
            Edge(15, "C", "E", 6),
            Edge(16, "E", "D", 7))
        : CreateGraph(["A", "B", "D"], Edge(11, "A", "D", 20), Edge(12, "A", "B", 10), Edge(13, "B", "D", 10));

    private static JourneyOracleGraph LaterVisit() => CreateGraph(
        ["A", "C", "B", "D"],
        Edge(11, "A", "B", 0),
        Edge(12, "A", "C", 9),
        Edge(13, "C", "B", 0),
        Edge(14, "B", "D", 1, start: 10, end: 11));

    private static JourneyOracleGraph SourceReturn() => CreateGraph(
        ["A", "B", "D"],
        Edge(11, "A", "B", 10, end: 1),
        Edge(12, "B", "A", 0, start: 10, end: 11),
        Edge(13, "A", "D", 5, start: 20, end: 21));

    private static JourneyOracleGraph Repeating(
        bool zero
    ) => CreateGraph(
        ["A", "B", "D"],
        Edge(
            11,
            "A",
            "B",
            zero
                ? 0
                : 1,
            end: 5),
        Edge(
            12,
            "B",
            "A",
            zero
                ? 0
                : 1,
            end: 5),
        Edge(
            13,
            "A",
            "D",
            1,
            start: zero
                ? 0
                : 4,
            end: zero
                ? 1
                : 5));

    private static JourneyOracleGraph FastestTie() => CreateGraph(
        ["A", "B", "C", "D"],
        Edge(11, "A", "D", 2, start: 10, end: 21),
        Edge(12, "A", "B", 1, end: 21),
        Edge(13, "B", "C", 0, end: 21),
        Edge(14, "C", "D", 1, end: 21));

    private static JourneyOracleGraph FinalTie() => CreateGraph(
        ["A", "B", "C", "D"],
        Edge(11, "A", "B", 1),
        Edge(12, "B", "D", 1),
        Edge(13, "A", "C", 1),
        Edge(14, "C", "D", 1));

    private static JourneyOracleGraph VisitWait(
        bool spent
    ) => CreateGraph(
        ["A", "B", "D"],
        Edge(11, "A", "B", 1, end: 1),
        Edge(
            12,
            "B",
            "A",
            1,
            start: spent
                ? 2
                : 1,
            end: spent
                ? 3
                : 2),
        Edge(
            13,
            "A",
            "D",
            1,
            start: spent
                ? 5
                : 4,
            end: spent
                ? 6
                : 5));

    private static JourneyOracleGraph NonFifo(
        bool intermediate
    )
    {
        var profile = new JourneyOracleEdge(
            intermediate
                ? 14
                : 11,
            intermediate
                ? "B"
                : "A",
            intermediate
                ? "D"
                : "B",
            [new JourneyOracleWindow(0, 30)],
            [
                new JourneyOracleSection(new JourneyOracleWindow(0, 10), 20, 0, 1),
                new JourneyOracleSection(new JourneyOracleWindow(10, 30), 1, 0, 1),
            ]);

        return intermediate
            ? CreateGraph(
                ["A", "C", "B", "D"],
                Edge(11, "A", "B", 0),
                Edge(12, "A", "C", 10),
                Edge(13, "C", "B", 0),
                profile)
            : CreateGraph(["A", "B"], profile);
    }

    private static GraphJourneyRequest CreateRequest(
        long start = 0,
        GraphJourneyObjective objective = GraphJourneyObjective.EarliestArrival,
        GraphJourneyStartMode mode = GraphJourneyStartMode.Exact,
        GraphJourneyWaitMode wait = GraphJourneyWaitMode.Allowed,
        long? perVisit = null,
        long? total = null,
        long? latestFirst = null,
        long? arrival = null,
        GraphEdgeAvailabilityRule rule = GraphEdgeAvailabilityRule.AtDeparture
    ) => new(
        Utc(start),
        mode,
        wait,
        objective,
        maximumWaitPerVisit: perVisit is { } maximum
            ? TimeSpan.FromTicks(maximum)
            : null,
        maximumTotalWait: total is { } budget
            ? TimeSpan.FromTicks(budget)
            : null,
        latestFirstDeparture: latestFirst is { } departure
            ? Utc(departure)
            : null,
        latestArrival: arrival is { } deadline
            ? Utc(deadline)
            : null,
        edgeAvailabilityRule: rule);

    private static GraphJourneyTraversal<string, string, int> Engine(
        IGraphJourneyReadSource<string, string, int> source,
        GraphJourneyReduction reductions = GraphJourneyReduction.All
    ) => new(source, defaults: s_observed, reductions: reductions);

    private static GraphJourneyNodeFacts<string> Node(
        string key,
        IGraphJourneyAvailabilitySource? availability = null
    ) => GraphJourneyReadSourceFixture<string>.Node(key, availability);

    private static GraphJourneyEdgeFacts<string, int> Facts(
        int key,
        string to,
        long duration
    ) => new(
        new GraphArc<string, int>(
            to,
            key,
            EdgeKind.Directed,
            false,
            true,
            true,
            false),
        Node(to),
        TimeSpan.FromTicks(duration));

    private static DateTime Utc(
        long ticks
    ) => new(ticks, DateTimeKind.Utc);

    private static void AssertReleased(
        GraphJourneyReadSourceFixture<string> source
    )
    {
        Assert.Equal(0, source.LiveJourneyCursors);
        Assert.False(source.ReaderOpen);
        Assert.NotNull(source.LastExecution);
        Assert.Equal(0, source.LastExecution.RetainedRecords);
    }

    private sealed record CaseData(
        JourneyOracleGraph Graph,
        string Target,
        GraphJourneyRequest Request,
        bool Exists,
        long? Arrival = null,
        long? Duration = null,
        int? Hops = null,
        long? First = null,
        long? Waiting = null,
        string Start = "A"
    );

    // WHY: Domain feeds the GraphDurationSection base; the sample points make this foreign section
    // realistic, and the test checks that Graph rejects it.
    // ReSharper disable NotAccessedPositionalProperty.Local
    private sealed record SamplePoints(
        GraphTimeWindow Domain,
        IReadOnlyList<(long Position, long Duration)> Points
    ) : GraphDurationSection(Domain);

    // ReSharper restore NotAccessedPositionalProperty.Local

    /// <summary>Supplies two bound populations without changing the actual A fixture implementation.</summary>
    private sealed class ScopedSource
        : IGraphJourneyReadSource<string, string, int>
    {
        private readonly GraphJourneyReadSourceFixture<string> _inner;

        public ScopedSource(
            string graphKey,
            GraphJourneyReadSourceFixture<string> inner
        )
        {
            _inner = inner;
            Graph = new GraphReference<string>(graphKey);
        }

        /// <inheritdoc />
        public GraphReference<string> Graph { get; }

        /// <inheritdoc />
        public GraphRules Rules => _inner.Rules;

        /// <inheritdoc />
        public IEqualityComparer<string> NodeComparer => _inner.NodeComparer;

        /// <inheritdoc />
        public IEqualityComparer<int> EdgeComparer => _inner.EdgeComparer;

        /// <inheritdoc />
        public bool IsTimeTranslationInvariant => _inner.IsTimeTranslationInvariant;

        /// <inheritdoc />
        public ValueTask<GraphNodeInspection<string>> InspectNodeAsync(
            string key,
            GraphExecutionScope execution,
            CancellationToken cancellationToken
        ) => _inner.InspectNodeAsync(key, execution, cancellationToken);

        /// <inheritdoc />
        public ValueTask<IGraphEdgeCursor<string, int>> OpenEdgesAsync(
            string canonicalNode,
            GraphTraversalDirection direction,
            GraphExecutionScope execution,
            CancellationToken cancellationToken
        ) => _inner.OpenEdgesAsync(canonicalNode, direction, execution, cancellationToken);

        /// <inheritdoc />
        public ValueTask<GraphJourneyNodeFacts<string>> InspectJourneyNodeAsync(
            string key,
            GraphExecutionScope execution,
            CancellationToken cancellationToken
        ) => _inner.InspectJourneyNodeAsync(key, execution, cancellationToken);

        /// <inheritdoc />
        public ValueTask<IGraphJourneyEdgeCursor<string, int>> OpenJourneyEdgesAsync(
            string canonicalNode,
            GraphTraversalDirection direction,
            GraphExecutionScope execution,
            CancellationToken cancellationToken
        ) => _inner.OpenJourneyEdgesAsync(canonicalNode, direction, execution, cancellationToken);
    }
}
