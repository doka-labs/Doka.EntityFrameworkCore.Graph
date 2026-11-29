namespace Doka.Graph.Tests;

public sealed class GraphJourneyRangeTests
{
    private readonly ITestOutputHelper _output;

    /// <summary>Receives diagnostic evidence for source-demand scheduling regressions.</summary>
    public GraphJourneyRangeTests(
        ITestOutputHelper output
    )
    {
        _output = output;
    }

    /// <summary>Lets a sufficient native proof close before unneeded target-tail source work uses its credit.</summary>
    [Theory]
    [InlineData(GraphJourneyObjective.Existence)]
    [InlineData(GraphJourneyObjective.Any)]
    [InlineData(GraphJourneyObjective.EarliestArrival)]
    [InlineData(GraphJourneyObjective.Fastest)]
    public async Task ExploreAsync_AValidNativeProof_PrecedesUncompetitiveTargetTailIoUnderOneTransition(
        GraphJourneyObjective objective
    )
    {
        // Arrange
        var target = new RecordingAvailability();
        var source = new GraphJourneyReadSourceFixture<string>(
            [Node("S"), Node("T", target)],
            [new JourneyTestEdge<string>(11, "S", "T", TimeSpan.FromTicks(1))]);

        var request = Request(0, GraphJourneyStartMode.AtOrAfter, objective);
        var traversal = Traversal(source);
        var options = new GraphQueryOptions
        {
            MaxExaminedTransitions = 1,
            MaxRetainedSearchStates = 256,
        };

        GraphJourneyExploration<string, string, int>? actual = null;

        // Act
        var error = await Record.ExceptionAsync(async () => actual = await traversal.ExploreAsync(
            "S",
            "T",
            request,
            options: options,
            direction: GraphTraversalDirection.Forward,
            cancellationToken: TestContext.Current.CancellationToken));

        // Assert
        WriteSourceObservation(request, source, target, actual, error);
        AssertSchedulingOwnersReleased(source, target);
        Assert.Equal(1, source.LastExecution!.ExaminedTransitions);
        Assert.False(source.IsTimeTranslationInvariant);
        Assert.Null(request.LatestFirstDepartureUtc);
        Assert.Null(request.LatestArrivalUtc);
        Assert.Null(error);
        Assert.NotNull(actual);
        Assert.True(actual.IsComplete);
        Assert.Equal(GraphStopReason.Completed, actual.StopReason);
        Assert.NotNull(actual.Result);
        Assert.True(actual.Result.Exists);
        Assert.Equal(objective, actual.Result.Objective);
        Assert.Equal(0, target.DedicatedTailOpenCalls);

        if (objective is GraphJourneyObjective.Existence)
        {
            Assert.Null(actual.Result.Journey);
            Assert.Null(actual.Incumbent);
        }
        else
        {
            var journey = Assert.IsType<GraphJourney<string, string, int>>(actual.Result.Journey);
            var journeyStep = Assert.Single(journey);
            Assert.Equal("S", journey.Start.Key);
            Assert.Equal("T", journey.End.Key);
            Assert.Equal(11, journeyStep.Edge.Key);
            Assert.Equal(1, journey.Duration.Ticks);
            Assert.NotNull(journey.FirstDepartureUtc);
            Assert.True(
                journey.FirstDepartureUtc.GetValueOrDefault()
                    .Ticks
                >= 0);

            Assert.True(journey.ArrivalUtc.Ticks < GraphTickRange.MaximumExclusive);

            if (objective is GraphJourneyObjective.EarliestArrival)
            {
                Assert.Equal(1, journey.ArrivalUtc.Ticks);
            }

            Assert.Equal(
                objective is GraphJourneyObjective.EarliestArrival or GraphJourneyObjective.Fastest,
                actual.Result.IsOptimal);
        }
    }

    /// <summary>Shows unnecessary tail I/O independently of a tight examination budget.</summary>
    [Fact]
    public async Task ExploreAsync_AValidNativeEarliestProof_OpensOnlyItsOrdinaryTargetSource()
    {
        // Arrange
        var target = new RecordingAvailability();
        var source = new GraphJourneyReadSourceFixture<string>(
            [Node("S"), Node("T", target)],
            [new JourneyTestEdge<string>(11, "S", "T", TimeSpan.FromTicks(1))]);

        var request = Request(0, GraphJourneyStartMode.AtOrAfter, GraphJourneyObjective.EarliestArrival);
        var traversal = Traversal(source);
        var options = new GraphQueryOptions
        {
            MaxExaminedTransitions = 100_000,
            MaxRetainedSearchStates = 256,
        };

        GraphJourneyExploration<string, string, int>? actual = null;

        // Act
        var error = await Record.ExceptionAsync(async () => actual = await traversal.ExploreAsync(
            "S",
            "T",
            request,
            options: options,
            direction: GraphTraversalDirection.Forward,
            cancellationToken: TestContext.Current.CancellationToken));

        // Assert
        WriteSourceObservation(request, source, target, actual, error);
        AssertSchedulingOwnersReleased(source, target);
        Assert.False(source.IsTimeTranslationInvariant);
        Assert.Null(request.LatestFirstDepartureUtc);
        Assert.Null(request.LatestArrivalUtc);
        Assert.Null(error);
        Assert.NotNull(actual);
        Assert.True(actual.IsComplete);
        Assert.Equal(GraphStopReason.Completed, actual.StopReason);
        Assert.NotNull(actual.Result);
        Assert.True(actual.Result.Exists);
        Assert.True(actual.Result.IsOptimal);
        var journey = Assert.IsType<GraphJourney<string, string, int>>(actual.Result.Journey);
        Assert.Single(journey);
        Assert.Equal(1, journey.ArrivalUtc.Ticks);
        Assert.Equal(1, journey.Duration.Ticks);
        Assert.Equal(1, target.OrdinaryOpenCalls);
        Assert.Equal(0, target.DedicatedTailOpenCalls);
        Assert.Equal(1, target.OpenCalls);
    }

    [Theory]
    [InlineData(GraphJourneyObjective.Existence)]
    [InlineData(GraphJourneyObjective.Any)]
    [InlineData(GraphJourneyObjective.EarliestArrival)]
    [InlineData(GraphJourneyObjective.Fastest)]
    public async Task ExecuteAsync_RelevantMPlusOne_IsRangeInabilityWithoutAnInventedDeadline(
        GraphJourneyObjective objective
    )
    {
        // Arrange
        var source = Direct(TimeSpan.FromTicks(1));
        var request = Request(DateTime.MaxValue.Ticks, GraphJourneyStartMode.Exact, objective);

        // Act
        var error = await Record.ExceptionAsync(async () => await Traversal(source)
            .ExecuteAsync(
                "S",
                "T",
                request,
                options: Measured(),
                direction: GraphTraversalDirection.Forward,
                cancellationToken: TestContext.Current.CancellationToken));

        // Assert
        Assert.Equal(
            GraphJourneyFailureReason.ArrivalNotRepresentable,
            Assert.IsType<GraphJourneyException>(error)
                .JourneyReason);

        Assert.Equal(0, source.LastExecution!.RetainedRecords);
        Assert.Equal(0, source.LiveJourneyCursors);
    }

    [Fact]
    public async Task ExecuteAsync_AnActualInclusiveArrivalDeadline_ExcludesTheSameWideCandidate()
    {
        // Arrange
        var source = Direct(TimeSpan.FromTicks(1));
        var request = new GraphJourneyRequest(
            Utc(DateTime.MaxValue.Ticks),
            GraphJourneyStartMode.Exact,
            GraphJourneyWaitMode.Allowed,
            GraphJourneyObjective.EarliestArrival,
            latestArrival: Utc(DateTime.MaxValue.Ticks));

        // Act
        var result = await Traversal(source)
            .ExecuteAsync(
                "S",
                "T",
                request,
                options: Measured(),
                direction: GraphTraversalDirection.Forward,
                cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(GraphJourneyOutcome.NoRoute, result.Outcome);
        Assert.Null(result.Journey);
        Assert.Equal(0, source.LastExecution!.RetainedRecords);
    }

    [Fact]
    public async Task ExecuteAsync_DurationProjection_KeepsItsExistingDistinctFailure()
    {
        // Arrange
        var duration = new JourneyLiteralDurations(
            [new GraphDurationContribution(default, new GraphDurationFunction((Int128)long.MaxValue + 1, 0, 1), 0)]);

        var source = new GraphJourneyReadSourceFixture<string>(
            [Node("S"), Node("T")],
            [new JourneyTestEdge<string>(11, "S", "T", DurationSource: duration)]);

        var request = Request(0, GraphJourneyStartMode.Exact, GraphJourneyObjective.EarliestArrival);

        // Act
        var error = await Record.ExceptionAsync(async () => await Traversal(source)
            .ExecuteAsync(
                "S",
                "T",
                request,
                options: Measured(),
                direction: GraphTraversalDirection.Forward,
                cancellationToken: TestContext.Current.CancellationToken));

        // Assert
        Assert.Equal(
            GraphDurationFailureReason.NotRepresentable,
            Assert.IsType<GraphDurationException>(error)
                .DurationReason);

        Assert.Equal(0, duration.LiveCursors);
        Assert.Equal(0, source.LastExecution!.RetainedRecords);
    }

    [Theory]
    [InlineData(GraphJourneyObjective.Existence)]
    [InlineData(GraphJourneyObjective.Any)]
    public async Task ExecuteAsync_ExistenceAndAny_ContinuePastAWideObligationToAValidWitness(
        GraphJourneyObjective objective
    )
    {
        // Arrange
        var source = new GraphJourneyReadSourceFixture<string>(
            [Node("S"), Node("T")],
            [
                new JourneyTestEdge<string>(11, "S", "T", TimeSpan.FromTicks(1)),
                new JourneyTestEdge<string>(12, "S", "T", TimeSpan.Zero),
            ],
            new GraphRules(GraphKind.Directed, isMultigraph: true));

        var request = Request(DateTime.MaxValue.Ticks, GraphJourneyStartMode.Exact, objective);

        // Act
        var result = await Traversal(source)
            .ExecuteAsync(
                "S",
                "T",
                request,
                options: Measured(),
                direction: GraphTraversalDirection.Forward,
                cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.True(result.Exists);
        Assert.False(result.IsOptimal);
        Assert.Equal(0, source.LastExecution!.RetainedRecords);

        if (objective is GraphJourneyObjective.Any)
        {
            Assert.NotNull(result.Journey);
            Assert.Equal(12, result.Journey[0].Edge.Key);
            Assert.Equal(DateTime.MaxValue.Ticks, result.Journey.ArrivalUtc.Ticks);
        }
        else
        {
            Assert.Null(result.Journey);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExecuteAsync_ACompetitiveLateFastestBoundary_CannotBeHiddenByARepresentableSlowerRoute(
        bool twoHopTie
    )
    {
        // Arrange
        var maximum = DateTime.MaxValue.Ticks;
        JourneyTestEdge<string>[] edges = twoHopTie
            ?
            [
                Edge(11, "S", "T", 1, maximum, maximum + 1), Edge(12, "S", "V", 0, 0, 1),
                Edge(13, "V", "T", 0, 1, 2),
            ]
            : [Edge(11, "S", "T", 1, maximum, maximum + 1), Edge(12, "S", "T", 2, 0, 1)];

        var source = new GraphJourneyReadSourceFixture<string>(
            [Node("S"), Node("V"), Node("T")],
            edges,
            new GraphRules(GraphKind.Directed, isMultigraph: true));

        var request = Request(0, GraphJourneyStartMode.AtOrAfter, GraphJourneyObjective.Fastest);

        // Act
        var error = await Record.ExceptionAsync(async () => await Traversal(source)
            .ExecuteAsync(
                "S",
                "T",
                request,
                options: Measured(),
                direction: GraphTraversalDirection.Forward,
                cancellationToken: TestContext.Current.CancellationToken));

        // Assert
        Assert.Equal(
            GraphJourneyFailureReason.ArrivalNotRepresentable,
            Assert.IsType<GraphJourneyException>(error)
                .JourneyReason);

        Assert.Equal(0, source.LastExecution!.RetainedRecords);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExecuteAsync_AValid_EqualOrBetterFullPairNeutralizesTheWideLowerPair(
        bool prefixNotTarget
    )
    {
        // Arrange
        var maximum = DateTime.MaxValue.Ticks;
        var source = new GraphJourneyReadSourceFixture<string>(
            [Node("S"), Node("V"), Node("T")],
            [
                Edge(
                    11,
                    "S",
                    prefixNotTarget
                        ? "V"
                        : "T",
                    1,
                    maximum,
                    maximum + 1),
                Edge(12, "S", "T", 1, 0, 1),
            ],
            new GraphRules(GraphKind.Directed, isMultigraph: true));

        var request = Request(0, GraphJourneyStartMode.AtOrAfter, GraphJourneyObjective.Fastest);

        // Act
        var result = await Traversal(source)
            .ExecuteAsync(
                "S",
                "T",
                request,
                options: Measured(),
                direction: GraphTraversalDirection.Forward,
                cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.True(result.IsOptimal);
        Assert.NotNull(result.Journey);
        Assert.Equal(1, result.Journey.Duration.Ticks);
        var journeyStep = Assert.Single(result.Journey);
        Assert.Equal(12, journeyStep.Edge.Key);
        Assert.Equal(0, source.LastExecution!.RetainedRecords);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExecuteAsync_ATrueFiniteKThroughout_EndIsNotReconstructedAsInfinity(
        bool finite
    )
    {
        // Arrange
        var source = Direct(
            TimeSpan.FromTicks(2),
            finite
                ? new JourneyLiteralAvailability(
                [
                    new GraphJourneyTemporalRange(null, (BigInteger)DateTime.MaxValue.Ticks + 1),
                ])
                : null);

        var request = new GraphJourneyRequest(
            Utc(DateTime.MaxValue.Ticks),
            GraphJourneyStartMode.Exact,
            GraphJourneyWaitMode.Allowed,
            GraphJourneyObjective.Any,
            edgeAvailabilityRule: GraphEdgeAvailabilityRule.Throughout);

        GraphJourneyResult<string, string, int>? result = null;

        // Act
        var error = await Record.ExceptionAsync(async () => result = await Traversal(source)
            .ExecuteAsync(
                "S",
                "T",
                request,
                options: Measured(),
                direction: GraphTraversalDirection.Forward,
                cancellationToken: TestContext.Current.CancellationToken));

        // Assert
        Assert.Equal(0, source.LastExecution!.RetainedRecords);

        if (finite)
        {
            Assert.Null(error);
            Assert.Equal(GraphJourneyOutcome.NoRoute, result?.Outcome);
        }
        else
        {
            Assert.Equal(
                GraphJourneyFailureReason.ArrivalNotRepresentable,
                Assert.IsType<GraphJourneyException>(error)
                    .JourneyReason);
        }
    }

    [Theory]
    [InlineData(2, true)]
    [InlineData(20, false)]
    public async Task ExecuteAsync_AProvedTrueTerminal_EndBeyondKExcludesOnlyArrivalsBeyondThatActualEnd(
        long duration,
        bool unresolved
    )
    {
        // Arrange
        var maximum = DateTime.MaxValue.Ticks;
        var availability =
            new JourneyLiteralAvailability([new GraphJourneyTemporalRange(null, (BigInteger)maximum + 11)]);

        var source = Direct(TimeSpan.FromTicks(duration), availability);
        var request = new GraphJourneyRequest(
            Utc(maximum),
            GraphJourneyStartMode.Exact,
            GraphJourneyWaitMode.Allowed,
            GraphJourneyObjective.Any,
            edgeAvailabilityRule: GraphEdgeAvailabilityRule.Throughout);

        GraphJourneyResult<string, string, int>? result = null;

        // Act
        var error = await Record.ExceptionAsync(async () => result = await Traversal(source)
            .ExecuteAsync(
                "S",
                "T",
                request,
                options: Measured(),
                direction: GraphTraversalDirection.Forward,
                cancellationToken: TestContext.Current.CancellationToken));

        // Assert
        Assert.Equal(0, source.LastExecution!.RetainedRecords);
        Assert.Equal(0, availability.LiveCursors);

        if (unresolved)
        {
            Assert.Equal(
                GraphJourneyFailureReason.ArrivalNotRepresentable,
                Assert.IsType<GraphJourneyException>(error)
                    .JourneyReason);

            Assert.Null(result);
        }
        else
        {
            Assert.Null(error);
            Assert.Equal(GraphJourneyOutcome.NoRoute, result?.Outcome);
        }
    }

    [Fact]
    public async Task ExecuteAsync_PartialTailMetadata_CannotTurnAWideContinuationIntoNoRoute()
    {
        // Arrange
        var source = Direct(TimeSpan.FromTicks(2), new IncompleteTail());
        var request = new GraphJourneyRequest(
            Utc(DateTime.MaxValue.Ticks),
            GraphJourneyStartMode.Exact,
            GraphJourneyWaitMode.Allowed,
            GraphJourneyObjective.Any,
            edgeAvailabilityRule: GraphEdgeAvailabilityRule.Throughout);

        // Act
        var error = await Record.ExceptionAsync(async () => await Traversal(source)
            .ExecuteAsync(
                "S",
                "T",
                request,
                options: Measured(),
                direction: GraphTraversalDirection.Forward,
                cancellationToken: TestContext.Current.CancellationToken));

        // Assert
        Assert.Equal(
            GraphJourneyFailureReason.ArrivalNotRepresentable,
            Assert.IsType<GraphJourneyException>(error)
                .JourneyReason);

        Assert.Equal(0, source.LastExecution!.RetainedRecords);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExecuteAsync_A_CompleteQualifiedTargetTailExcludesTheWideArrivalBeforeNativeProjection(
        bool finiteWindow
    )
    {
        // Arrange
        var maximum = DateTime.MaxValue.Ticks;
        GraphJourneyTemporalRange[] windows = finiteWindow
            ? [new GraphJourneyTemporalRange(maximum, (BigInteger)maximum + 1)]
            : [];

        var target = new JourneyLiteralAvailability(windows);
        var source = new GraphJourneyReadSourceFixture<string>(
            [Node("S"), Node("T", target)],
            [new JourneyTestEdge<string>(11, "S", "T", TimeSpan.FromTicks(1))]);

        var request = Request(maximum, GraphJourneyStartMode.Exact, GraphJourneyObjective.Any);
        GraphJourneyResult<string, string, int>? result = null;

        // Act
        var error = await Record.ExceptionAsync(async () => result = await Traversal(source)
            .ExecuteAsync(
                "S",
                "T",
                request,
                options: Measured(),
                direction: GraphTraversalDirection.Forward,
                cancellationToken: TestContext.Current.CancellationToken));

        // Assert
        Assert.Equal(0, source.LastExecution!.RetainedRecords);
        Assert.Equal(0, source.LiveJourneyCursors);
        Assert.Equal(0, target.LiveCursors);
        Assert.Null(error);
        Assert.NotNull(result);
        Assert.Equal(GraphJourneyOutcome.NoRoute, result.Outcome);
        Assert.Null(result.Journey);
    }

    [Fact]
    public async Task ExecuteAsync_AnUnprojectableArrival_NeverBecomesAFakeTargetSourceDemand()
    {
        // Arrange
        var target = new TargetProbe();
        var source = new GraphJourneyReadSourceFixture<string>(
            [Node("S"), Node("T", target)],
            [new JourneyTestEdge<string>(11, "S", "T", TimeSpan.FromTicks(1))]);

        var request = Request(DateTime.MaxValue.Ticks, GraphJourneyStartMode.Exact, GraphJourneyObjective.Any);

        // Act
        var error = await Record.ExceptionAsync(async () => await Traversal(source)
            .ExecuteAsync(
                "S",
                "T",
                request,
                options: Measured(),
                direction: GraphTraversalDirection.Forward,
                cancellationToken: TestContext.Current.CancellationToken));

        // Assert
        Assert.IsType<GraphJourneyException>(error);
        Assert.Equal(1, target.OpenCalls);
        Assert.Equal(new GraphTickRange(DateTime.MaxValue.Ticks, GraphTickRange.MaximumExclusive), target.LastDemand);
        Assert.Equal(0, source.LastExecution!.RetainedRecords);
    }

    [Theory]
    [InlineData(2, true)]
    [InlineData(20, false)]
    public async Task ExecuteAsync_AQualifiedTrueTarget_EndBeyondKExcludesOnlyArrivalsBeyondThatEnd(
        long duration,
        bool unresolved
    )
    {
        // Arrange
        var maximum = DateTime.MaxValue.Ticks;
        var target = new JourneyLiteralAvailability([new GraphJourneyTemporalRange(maximum, (BigInteger)maximum + 11)]);
        var source = new GraphJourneyReadSourceFixture<string>(
            [Node("S"), Node("T", target)],
            [new JourneyTestEdge<string>(11, "S", "T", TimeSpan.FromTicks(duration))]);

        var request = Request(maximum, GraphJourneyStartMode.Exact, GraphJourneyObjective.Any);
        GraphJourneyResult<string, string, int>? result = null;

        // Act
        var error = await Record.ExceptionAsync(async () => result = await Traversal(source)
            .ExecuteAsync(
                "S",
                "T",
                request,
                options: Measured(),
                direction: GraphTraversalDirection.Forward,
                cancellationToken: TestContext.Current.CancellationToken));

        // Assert
        Assert.Equal(0, source.LastExecution!.RetainedRecords);
        Assert.Equal(0, target.LiveCursors);

        if (unresolved)
        {
            Assert.Equal(
                GraphJourneyFailureReason.ArrivalNotRepresentable,
                Assert.IsType<GraphJourneyException>(error)
                    .JourneyReason);

            Assert.Null(result);
        }
        else
        {
            Assert.Null(error);
            Assert.Equal(GraphJourneyOutcome.NoRoute, result?.Outcome);
        }
    }

    [Fact]
    public async Task ExecuteAsync_AnActualTargetExclusion_PrecedesDurationProjectionFailure()
    {
        // Arrange
        var target = new JourneyLiteralAvailability([]);
        var duration = new JourneyLiteralDurations(
            [new GraphDurationContribution(default, new GraphDurationFunction((Int128)long.MaxValue + 1, 0, 1), 0)]);

        var source = new GraphJourneyReadSourceFixture<string>(
            [Node("S"), Node("T", target)],
            [new JourneyTestEdge<string>(11, "S", "T", DurationSource: duration)]);

        var request = Request(0, GraphJourneyStartMode.Exact, GraphJourneyObjective.Any);

        // Act
        var result = await Traversal(source)
            .ExecuteAsync(
                "S",
                "T",
                request,
                options: Measured(),
                direction: GraphTraversalDirection.Forward,
                cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(GraphJourneyOutcome.NoRoute, result.Outcome);
        Assert.Null(result.Journey);
        Assert.Equal(0, duration.LiveCursors);
        Assert.Equal(0, target.LiveCursors);
        Assert.Equal(0, source.LastExecution!.RetainedRecords);
    }

    [Fact]
    public async Task ExecuteAsync_AnUnavailableImmediateIntermediateTailAlso_ExcludesItsWideContinuation()
    {
        // Arrange
        var intermediate = new JourneyLiteralAvailability([]);
        var source = new GraphJourneyReadSourceFixture<string>(
            [Node("S"), Node("V", intermediate), Node("T")],
            [
                new JourneyTestEdge<string>(11, "S", "V", TimeSpan.FromTicks(1)),
                new JourneyTestEdge<string>(12, "V", "T", TimeSpan.Zero),
            ]);

        var request = Request(DateTime.MaxValue.Ticks, GraphJourneyStartMode.Exact, GraphJourneyObjective.Any);

        // Act
        var result = await Traversal(source)
            .ExecuteAsync(
                "S",
                "T",
                request,
                options: Measured(),
                direction: GraphTraversalDirection.Forward,
                cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(GraphJourneyOutcome.NoRoute, result.Outcome);
        Assert.Null(result.Journey);
        Assert.Equal(2, source.JourneyInspectCalls);
        Assert.Equal(1, intermediate.OpenCalls);
        Assert.Equal(0, intermediate.LiveCursors);
        Assert.Equal(0, source.LastExecution!.RetainedRecords);
    }

    [Fact]
    public async Task ExecuteAsync_AFilteredAwayFutureTargetWindow_WithholdsExclusionEvenAfterNativeCompletion()
    {
        // Arrange
        var maximum = DateTime.MaxValue.Ticks;
        var k = (BigInteger)maximum + 1;
        var target = new JourneyLiteralAvailability(
        [
            new GraphJourneyTemporalRange(maximum, k), new GraphJourneyTemporalRange(k, k + 10),
        ]);

        var source = new GraphJourneyReadSourceFixture<string>(
            [Node("S"), Node("T", target)],
            [new JourneyTestEdge<string>(11, "S", "T", TimeSpan.FromTicks(1))]);

        var request = Request(maximum, GraphJourneyStartMode.Exact, GraphJourneyObjective.Any);

        // Act
        var error = await Record.ExceptionAsync(async () => await Traversal(source)
            .ExecuteAsync(
                "S",
                "T",
                request,
                options: new GraphQueryOptions
                {
                    MaxExaminedTransitions = 1,
                    MaxRetainedSearchStates = 256,
                },
                direction: GraphTraversalDirection.Forward,
                cancellationToken: TestContext.Current.CancellationToken));

        // Assert
        Assert.Equal(
            GraphJourneyFailureReason.ArrivalNotRepresentable,
            Assert.IsType<GraphJourneyException>(error)
                .JourneyReason);

        Assert.Equal(1, target.OpenCalls);
        Assert.Equal(0, target.LiveCursors);
        Assert.Equal(1, source.LastExecution!.ExaminedTransitions);
        Assert.Equal(0, source.LastExecution.RetainedRecords);
    }

    [Theory]
    [InlineData((int)TailFault.PrematureEof)]
    [InlineData((int)TailFault.RequestedMismatch)]
    [InlineData((int)TailFault.SourceError)]
    [InlineData((int)TailFault.OwnedReadBudget)]
    [InlineData((int)TailFault.OwnedCleanupBudget)]
    [InlineData((int)TailFault.OwnedAsyncCleanupBudget)]
    [InlineData((int)TailFault.SourceAndCleanup)]
    public async Task ExploreAsync_TargetTailFailures_PreserveTheirActualOriginAndRetireEveryOwner(
        int faultValue
    )
    {
        // Arrange
        var fault = (TailFault)faultValue;
        var clock = new TailClock();
        var target = new FailingTail(fault, clock);
        var source = new GraphJourneyReadSourceFixture<string>(
            [Node("S"), Node("T", target)],
            [new JourneyTestEdge<string>(11, "S", "T", TimeSpan.FromTicks(1))]);

        var request = Request(DateTime.MaxValue.Ticks, GraphJourneyStartMode.Exact, GraphJourneyObjective.Any);
        GraphJourneyExploration<string, string, int>? result = null;

        // Act
        var error = await Record.ExceptionAsync(async () => result = await
            new GraphJourneyTraversal<string, string, int>(source, timeProvider: clock).ExploreAsync(
                "S",
                "T",
                request,
                options: new GraphQueryOptions
                {
                    MaxElapsedTime = TimeSpan.FromTicks(1),
                    MaxRetainedSearchStates = 256,
                },
                direction: GraphTraversalDirection.Forward,
                cancellationToken: TestContext.Current.CancellationToken));

        // Assert
        Assert.Equal(0, source.LastExecution!.RetainedRecords);
        Assert.Equal(0, source.LiveJourneyCursors);
        Assert.Equal(0, target.LiveCursors);
        Assert.Equal(1, target.DisposeCalls);

        if (fault is TailFault.OwnedReadBudget)
        {
            var marker = Assert.IsType<GraphBudgetExceededException>(target.BudgetFailure);
            Assert.Null(error);
            Assert.NotNull(result);
            Assert.False(result.IsComplete);
            Assert.Null(result.Result);
            Assert.Null(result.Incumbent);
            Assert.Equal(GraphStopReason.ElapsedTimeLimit, result.StopReason);
            Assert.True(source.LastExecution.IsEligibleBudgetStop(marker));
            Assert.False(marker.HasCleanupOrigin);
        }
        else if (fault is TailFault.OwnedCleanupBudget or TailFault.OwnedAsyncCleanupBudget)
        {
            var marker = Assert.IsType<GraphBudgetExceededException>(target.BudgetFailure);
            Assert.Same(marker, error);
            Assert.Null(result);
            Assert.True(source.LastExecution.IsOwnedBudgetFailure(marker));
            Assert.True(marker.HasCleanupOrigin);
            Assert.False(source.LastExecution.IsEligibleBudgetStop(marker));
        }
        else if (fault is TailFault.SourceAndCleanup)
        {
            var aggregate = Assert.IsType<AggregateException>(error);
            Assert.Collection(
                aggregate.InnerExceptions,
                first => Assert.Same(target.SourceFailure, first),
                second => Assert.Same(target.CleanupFailure, second));

            Assert.Null(result);
        }
        else if (fault is TailFault.SourceError)
        {
            Assert.Same(target.SourceFailure, error);
            Assert.Null(result);
        }
        else
        {
            Assert.IsType<InvalidOperationException>(error);
            Assert.Null(result);
        }
    }

    [Fact]
    public async Task ExecuteAsync_AValid_EqualFullPairCanCloseAfterAQualifiedPossibleWideTargetTail()
    {
        // Arrange
        var maximum = DateTime.MaxValue.Ticks;
        var target = new JourneyLiteralAvailability([new GraphJourneyTemporalRange(0, (BigInteger)maximum + 11)]);
        var source = new GraphJourneyReadSourceFixture<string>(
            [Node("S"), Node("T", target)],
            [Edge(11, "S", "T", 1, maximum, maximum + 1), Edge(12, "S", "T", 1, 0, 1)],
            new GraphRules(GraphKind.Directed, isMultigraph: true));

        var request = Request(0, GraphJourneyStartMode.AtOrAfter, GraphJourneyObjective.Fastest);

        // Act
        var result = await Traversal(source)
            .ExecuteAsync(
                "S",
                "T",
                request,
                options: Measured(),
                direction: GraphTraversalDirection.Forward,
                cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.NotNull(result.Journey);
        Assert.True(result.IsOptimal);
        var journeyStep = Assert.Single(result.Journey);
        Assert.Equal(12, journeyStep.Edge.Key);
        Assert.Equal(1, result.Journey.Duration.Ticks);
        Assert.Equal(0, target.LiveCursors);
        Assert.Equal(0, source.LastExecution!.RetainedRecords);
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(2, true)]
    public async Task ExploreAsync_DisjointQualifiedTailDomains_CannotCloneTheirFirstAnalysisCredit(
        long work,
        bool complete
    )
    {
        // Arrange
        var maximum = DateTime.MaxValue.Ticks;
        var k = (BigInteger)maximum + 1;
        var target = new QualifiedTail(
        [
            new GraphJourneyTemporalRange(maximum, k), new GraphJourneyTemporalRange(k + 5, k + 6),
        ]);

        var source = new GraphJourneyReadSourceFixture<string>(
            [Node("S"), Node("T", target)],
            [new JourneyTestEdge<string>(11, "S", "T", TimeSpan.FromTicks(2))]);

        var request = Request(maximum, GraphJourneyStartMode.Exact, GraphJourneyObjective.Any);

        // Act
        var result = await Traversal(source)
            .ExploreAsync(
                "S",
                "T",
                request,
                options: new GraphQueryOptions
                {
                    MaxExaminedTransitions = work,
                    MaxRetainedSearchStates = 256,
                },
                direction: GraphTraversalDirection.Forward,
                cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(complete, result.IsComplete);
        Assert.Null(result.Incumbent);
        Assert.Equal(work, source.LastExecution!.ExaminedTransitions);
        Assert.Equal(0, source.LastExecution.RetainedRecords);
        Assert.Equal(0, target.LiveCursors);

        if (complete)
        {
            Assert.Equal(GraphJourneyOutcome.NoRoute, result.Result?.Outcome);
        }
        else
        {
            Assert.Null(result.Result);
            Assert.Equal(GraphStopReason.TransitionLimit, result.StopReason);
        }
    }

    [Theory]
    [InlineData(6, false)]
    [InlineData(7, true)]
    public async Task ReadAsync_TailHandoffCountsBothInputRowsAndCopiedRowsUntilTheirOwners_Close(
        long capacity,
        bool complete
    )
    {
        // Arrange
        var maximum = DateTime.MaxValue.Ticks;
        var k = (BigInteger)maximum + 1;
        var source = new QualifiedTail(
        [
            new GraphJourneyTemporalRange(maximum, k), new GraphJourneyTemporalRange(k + 5, k + 6),
        ]);

        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = capacity },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        // WHY: This consumer owns the helper record. Peak7 is helper1 + cursor1 + input batch1
        // + two input rows + two copied rows; cursor/input retirement leaves helper1 + copies2.
        execution.Retain(1);
        var tail = new GraphJourneyTargetTail(source, execution, new GraphJourneyDiagnostics());

        // Act
        var error = await Record.ExceptionAsync(async () =>
            await tail.ReadAsync(TestContext.Current.CancellationToken));

        var held = execution.RetainedRecords;
        var ready = tail.IsComplete;
        var copied = ready
            ? tail.Windows.Length
            : 0;

        await tail.DisposeAsync();
        execution.Release(1);

        // Assert
        Assert.Equal(complete, ready);
        Assert.Equal(capacity, execution.PeakRetainedRecords);
        Assert.Equal(
            complete
                ? 3
                : 1,
            held);

        Assert.Equal(
            complete
                ? 2
                : 0,
            copied);

        Assert.Equal(0, source.LiveCursors);
        Assert.Equal(0, execution.RetainedRecords);

        if (complete)
        {
            Assert.Null(error);
        }
        else
        {
            Assert.Equal(
                GraphBudgetKind.RetainedSearchStates,
                Assert.IsType<GraphBudgetExceededException>(error)
                    .Budget);
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task ExploreAsync_QualifiedWideExclusionAndItsNativeConsequence_ShareOneActualDomainFrame(
        long work
    )
    {
        // Arrange
        var target =
            new JourneyLiteralAvailability([new GraphJourneyTemporalRange(0, GraphTickRange.MaximumExclusive)]);

        var source = new GraphJourneyReadSourceFixture<string>(
            [Node("S"), Node("T", target)],
            [new JourneyTestEdge<string>(11, "S", "T", TimeSpan.FromTicks(1))]);

        var request = Request(0, GraphJourneyStartMode.AtOrAfter, GraphJourneyObjective.EarliestArrival);

        // Act
        var result = await Traversal(source)
            .ExploreAsync(
                "S",
                "T",
                request,
                options: new GraphQueryOptions
                {
                    MaxExaminedTransitions = work,
                    MaxRetainedSearchStates = 256,
                },
                direction: GraphTraversalDirection.Forward,
                cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.True(result.IsComplete);
        Assert.Equal(1, source.LastExecution!.ExaminedTransitions);
        Assert.Equal(0, source.LastExecution.RetainedRecords);
        Assert.Equal(1, target.OpenCalls);
        Assert.Equal(0, target.LiveCursors);
        Assert.NotNull(result.Result);
        Assert.NotNull(result.Result.Journey);
        Assert.Equal(1, result.Result.Journey.ArrivalUtc.Ticks);
        Assert.Single(result.Result.Journey);
    }

    [Fact]
    public async Task ExecuteAsync_PartialTailMetadata_WaitsForTheHandedOffFutureDomainBeforeExclusion()
    {
        // Arrange
        var maximum = DateTime.MaxValue.Ticks;
        var k = (BigInteger)maximum + 1;
        var target =
            new QualifiedTail(
                [new GraphJourneyTemporalRange(maximum, k), new GraphJourneyTemporalRange(k, k + 10)],
                rowsPerRead: 1,
                partialCertificate: true);

        var source = new GraphJourneyReadSourceFixture<string>(
            [Node("S"), Node("T", target)],
            [new JourneyTestEdge<string>(11, "S", "T", TimeSpan.FromTicks(1))]);

        var request = Request(maximum, GraphJourneyStartMode.Exact, GraphJourneyObjective.Any);

        // Act
        var error = await Record.ExceptionAsync(async () => await Traversal(source)
            .ExecuteAsync(
                "S",
                "T",
                request,
                options: Measured(),
                direction: GraphTraversalDirection.Forward,
                cancellationToken: TestContext.Current.CancellationToken));

        // Assert
        Assert.Equal(
            GraphJourneyFailureReason.ArrivalNotRepresentable,
            Assert.IsType<GraphJourneyException>(error)
                .JourneyReason);

        Assert.Equal(2, target.ReadCalls);
        Assert.Equal(0, target.LiveCursors);
        Assert.Equal(0, source.LastExecution!.RetainedRecords);
    }

    [Fact]
    public async Task ExecuteAsync_CertifiedTargetDomains_RefineTheMinimumWidePairBeforeComparingAnIncumbent()
    {
        // Arrange
        var maximum = DateTime.MaxValue.Ticks;
        var target = new QualifiedTail(
        [
            new GraphJourneyTemporalRange(2, 3),
            new GraphJourneyTemporalRange((BigInteger)maximum + 2, (BigInteger)maximum + 4),
        ]);

        var duration = new JourneyLiteralDurations(
        [
            new GraphDurationContribution(
                new GraphJourneyTemporalRange(
                    maximum - 2,
                    (BigInteger)maximum + 1),
                new GraphDurationFunction(5, -2, 1),
                maximum - 2),
        ]);

        var source = new GraphJourneyReadSourceFixture<string>(
            [Node("S"), Node("T", target)],
            [
                new JourneyTestEdge<string>(
                    11,
                    "S",
                    "T",
                    DurationSource: duration,
                    Availability: new JourneyLiteralAvailability(
                    [
                        new GraphJourneyTemporalRange(maximum - 2, (BigInteger)maximum + 1),
                    ])),
                Edge(12, "S", "T", 2, 0, 1),
            ],
            new GraphRules(GraphKind.Directed, isMultigraph: true));

        var request = Request(0, GraphJourneyStartMode.AtOrAfter, GraphJourneyObjective.Fastest);

        // Act
        var result = await Traversal(source)
            .ExecuteAsync(
                "S",
                "T",
                request,
                options: Measured(),
                direction: GraphTraversalDirection.Forward,
                cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.NotNull(result.Journey);
        Assert.True(result.IsOptimal);
        var journeyStep = Assert.Single(result.Journey);
        Assert.Equal(12, journeyStep.Edge.Key);
        Assert.Equal(2, result.Journey.Duration.Ticks);
        Assert.Equal(0, target.LiveCursors);
        Assert.Equal(0, duration.LiveCursors);
        Assert.Equal(0, source.LastExecution!.RetainedRecords);
    }

    [Fact]
    public async Task ExecuteAsync_A_CompleteTargetTailCanRequireSeveralBoundedSourceBatchesWithoutAHorizon()
    {
        // Arrange
        var maximum = DateTime.MaxValue.Ticks;
        var k = (BigInteger)maximum + 1;
        var rows = new GraphJourneyTemporalRange[260];
        rows[0] = new GraphJourneyTemporalRange(maximum, k);

        for (var index = 1; index < rows.Length; index++)
        {
            rows[index] = new GraphJourneyTemporalRange(k + 3 * index, k + 3 * index + 1);
        }

        var target = new QualifiedTail(rows);
        var source = new GraphJourneyReadSourceFixture<string>(
            [Node("S"), Node("T", target)],
            [new JourneyTestEdge<string>(11, "S", "T", TimeSpan.FromTicks(2))]);

        var request = Request(maximum, GraphJourneyStartMode.Exact, GraphJourneyObjective.Any);

        // Act
        var result = await Traversal(source)
            .ExecuteAsync(
                "S",
                "T",
                request,
                options: new GraphQueryOptions
                {
                    MaxExaminedTransitions = 260,
                    MaxRetainedSearchStates = 1024,
                },
                direction: GraphTraversalDirection.Forward,
                cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(GraphJourneyOutcome.NoRoute, result.Outcome);
        Assert.Equal(3, target.ReadCalls);
        Assert.Equal(260, source.LastExecution!.ExaminedTransitions);
        Assert.Equal(0, source.LastExecution.RetainedRecords);
        Assert.Equal(0, target.LiveCursors);
    }

    [Fact]
    public void Add_AMinimumBoundarySummary_RetainsOneRealRecordAcrossUpdatesAndReleasesIt()
    {
        // Arrange
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 1 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var boundaries = new GraphJourneyRangeObligations(execution);

        // Act
        boundaries.Add(new GraphJourneyPriority(9, 2), false);
        boundaries.Add(new GraphJourneyPriority(10, 1), true);
        boundaries.Add(new GraphJourneyPriority(9, 1), false);
        var retained = execution.RetainedRecords;
        var minimum = boundaries.Minimum;
        boundaries.Dispose();

        // Assert
        Assert.Equal(1, retained);
        Assert.Equal(new GraphJourneyPriority(9, 1), minimum);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExecuteAsync_OrdinaryCompletionBeforeK_ReusesItsActualGlobalTailProofWithoutAnotherSourceDemand(
        bool nativeAvailable
    )
    {
        // Arrange
        var maximum = DateTime.MaxValue.Ticks;
        var target = new RecordingAvailability(
        [
            new GraphJourneyTemporalRange(
                0,
                nativeAvailable
                    ? 2
                    : 1),
        ]);

        var duration = new JourneyLiteralDurations(
        [
            new GraphDurationContribution(
                new GraphJourneyTemporalRange(0, 2),
                new GraphDurationFunction(1, maximum - 1, 1),
                0),
        ]);

        var source = new GraphJourneyReadSourceFixture<string>(
            [Node("S"), Node("T", target)],
            [
                new JourneyTestEdge<string>(
                    11,
                    "S",
                    "T",
                    DurationSource: duration,
                    Availability: new JourneyLiteralAvailability([new GraphJourneyTemporalRange(0, 2)])),
            ]);

        var request = Request(0, GraphJourneyStartMode.AtOrAfter, GraphJourneyObjective.EarliestArrival);

        // Act
        var result = await Traversal(source)
            .ExecuteAsync(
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
        Assert.Equal(nativeAvailable, result.Exists);
        AssertSchedulingOwnersReleased(source, target);
        Assert.Equal(1, source.LastExecution!.ExaminedTransitions);
        var demand = Assert.Single(target.Demands);
        Assert.Equal(new GraphTickRange(1, 2), demand);
        Assert.Equal(0, target.DedicatedTailOpenCalls);

        if (nativeAvailable)
        {
            Assert.NotNull(result.Journey);
            Assert.Equal(1, result.Journey.ArrivalUtc.Ticks);
            Assert.Single(result.Journey);
        }
        else
        {
            Assert.Equal(GraphJourneyOutcome.NoRoute, result.Outcome);
            Assert.Null(result.Journey);
        }
    }

    [Fact]
    public async Task ExecuteAsync_AStrictlyCompetitiveUnknownFastestWideFamily_CannotBeHiddenByAnOrdinaryCostTwoRoute()
    {
        // Arrange
        var maximum = DateTime.MaxValue.Ticks;
        var k = (BigInteger)maximum + 1;
        var target = new RecordingAvailability(
        [
            new GraphJourneyTemporalRange(0, maximum), new GraphJourneyTemporalRange(k, k + 10),
        ]);

        var duration = new JourneyLiteralDurations(
        [
            new GraphDurationContribution(
                new GraphJourneyTemporalRange(0, k),
                new GraphDurationFunction((Int128)2 * maximum, -1, maximum),
                0),
        ]);

        var source = new GraphJourneyReadSourceFixture<string>(
            [Node("S"), Node("T", target)],
            [new JourneyTestEdge<string>(11, "S", "T", DurationSource: duration)]);

        var request = Request(0, GraphJourneyStartMode.AtOrAfter, GraphJourneyObjective.Fastest);

        // Act
        var error = await Record.ExceptionAsync(async () => await Traversal(source)
            .ExecuteAsync(
                "S",
                "T",
                request,
                options: new GraphQueryOptions
                {
                    MaxExaminedTransitions = 1,
                    MaxRetainedSearchStates = 256,
                },
                direction: GraphTraversalDirection.Forward,
                cancellationToken: TestContext.Current.CancellationToken));

        // Assert
        AssertSchedulingOwnersReleased(source, target);
        Assert.Equal(
            GraphJourneyFailureReason.ArrivalNotRepresentable,
            Assert.IsType<GraphJourneyException>(error)
                .JourneyReason);

        Assert.Equal(1, source.LastExecution!.ExaminedTransitions);
        Assert.Equal(1, target.DedicatedTailOpenCalls);
        Assert.Equal(0, target.OrdinaryOpenCalls);
    }

    [Fact]
    public async Task ExecuteAsync_AnOrdinaryWitnessWithAn_EqualFullPairCanFinishWithoutOpeningItsPendingWideProof()
    {
        // Arrange
        var target =
            new RecordingAvailability([new GraphJourneyTemporalRange(0, (BigInteger)DateTime.MaxValue.Ticks + 11)]);

        var source = new GraphJourneyReadSourceFixture<string>(
            [Node("S"), Node("T", target)],
            [new JourneyTestEdge<string>(11, "S", "T", TimeSpan.FromTicks(1))]);

        var request = Request(0, GraphJourneyStartMode.AtOrAfter, GraphJourneyObjective.Fastest);

        // Act
        var result = await Traversal(source)
            .ExecuteAsync(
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
        AssertSchedulingOwnersReleased(source, target);
        Assert.NotNull(result.Journey);
        Assert.True(result.IsOptimal);
        Assert.Equal(1, result.Journey.Duration.Ticks);
        Assert.Single(result.Journey);
        Assert.Equal(1, source.LastExecution!.ExaminedTransitions);
        Assert.Equal(1, target.OrdinaryOpenCalls);
        Assert.Equal(0, target.DedicatedTailOpenCalls);
    }

    private void WriteSourceObservation(
        GraphJourneyRequest request,
        GraphJourneyReadSourceFixture<string> source,
        RecordingAvailability target,
        GraphJourneyExploration<string, string, int>? actual,
        Exception? error
    )
    {
        _output.WriteLine(
            $"objective={request.Objective}; complete={actual?.IsComplete}; stop={actual?.StopReason}; "
            + $"work={source.LastExecution?.ExaminedTransitions}; peak={source.LastExecution?.PeakRetainedRecords}; "
            + $"opens={target.OpenCalls}; ordinary={target.OrdinaryOpenCalls}; tails={target.DedicatedTailOpenCalls}; "
            + $"error={error?.GetType().Name ?? "none"}.");

        for (var index = 0; index < target.Demands.Count; index++)
        {
            var demand = target.Demands[index];
            _output.WriteLine($"target demand {index}: [{demand.StartInclusive},{demand.EndExclusive}).");
        }
    }

    private static void AssertSchedulingOwnersReleased(
        GraphJourneyReadSourceFixture<string> source,
        RecordingAvailability target
    )
    {
        Assert.NotNull(source.LastExecution);
        Assert.Equal(0, source.LastExecution.RetainedRecords);
        Assert.Equal(0, source.LiveJourneyCursors);
        Assert.False(source.ReaderOpen);
        Assert.Equal(0, target.LiveCursors);
    }

    private static GraphJourneyReadSourceFixture<string> Direct(
        TimeSpan duration,
        IGraphJourneyAvailabilitySource? availability = null
    ) => new(
        [Node("S"), Node("T")],
        [new JourneyTestEdge<string>(11, "S", "T", duration, Availability: availability)]);

    private static JourneyTestEdge<string> Edge(
        int key,
        string from,
        string to,
        long duration,
        long first,
        long end
    ) => new(
        key,
        from,
        to,
        TimeSpan.FromTicks(duration),
        Availability: new JourneyLiteralAvailability([new GraphJourneyTemporalRange(first, end)]));

    private static GraphJourneyNodeFacts<string> Node(
        string key,
        IGraphJourneyAvailabilitySource? availability = null
    ) => GraphJourneyReadSourceFixture<string>.Node(key, availability);

    private static GraphJourneyRequest Request(
        long reference,
        GraphJourneyStartMode start,
        GraphJourneyObjective objective
    ) => new(Utc(reference), start, GraphJourneyWaitMode.Allowed, objective);

    private static GraphJourneyTraversal<string, string, int> Traversal(
        GraphJourneyReadSourceFixture<string> source
    ) => new(source);

    private static GraphQueryOptions Measured() => new() { MaxRetainedSearchStates = 10_000 };

    private static DateTime Utc(
        long ticks
    ) => new(ticks, DateTimeKind.Utc);

    /// <summary>Records actual demands while returning the truthful literal producer's unchanged real cursor.</summary>
    private sealed class RecordingAvailability : IGraphJourneyAvailabilitySource
    {
        private readonly JourneyLiteralAvailability _inner;

        internal RecordingAvailability() : this([new GraphJourneyTemporalRange(0, GraphTickRange.MaximumExclusive)]) { }

        internal RecordingAvailability(
            ReadOnlySpan<GraphJourneyTemporalRange> windows
        )
        {
            _inner = new JourneyLiteralAvailability(windows);
        }

        internal List<GraphTickRange> Demands { get; } = [];

        internal int OpenCalls => _inner.OpenCalls;

        internal int LiveCursors => _inner.LiveCursors;

        internal int OrdinaryOpenCalls => OpenCalls - DedicatedTailOpenCalls;

        internal int DedicatedTailOpenCalls
        {
            get
            {
                var count = 0;

                // WHY: Count complete maximal-tick tail demands directly in the indexed recording.
                // ReSharper disable once ForCanBeConvertedToForeach
                // ReSharper disable once LoopCanBeConvertedToQuery
                for (var index = 0; index < Demands.Count; index++)
                {
                    var demand = Demands[index];

                    if (demand.StartInclusive == DateTime.MaxValue.Ticks
                        && demand.EndExclusive == GraphTickRange.MaximumExclusive)
                    {
                        count++;
                    }
                }

                return count;
            }
        }

        /// <inheritdoc />
        public bool IsUnbounded => _inner.IsUnbounded;

        /// <inheritdoc />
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

    /// <summary>Hands off its complete finite true tail rather than filtering away future domains.</summary>
    private sealed class QualifiedTail : IGraphJourneyAvailabilitySource
    {
        private readonly bool _partialCertificate;
        private readonly int _rowsPerRead;
        private readonly GraphJourneyTemporalRange[] _windows;

        internal QualifiedTail(
            ReadOnlySpan<GraphJourneyTemporalRange> windows,
            int rowsPerRead = 128,
            bool partialCertificate = false
        )
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(rowsPerRead);

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            _windows = windows.ToArray();
            _rowsPerRead = rowsPerRead;
            _partialCertificate = partialCertificate;
        }

        internal int ReadCalls { get; private set; }

        internal int LiveCursors { get; private set; }

        public bool IsUnbounded => false;

        public ValueTask<IGraphJourneyAvailabilityCursor> OpenAsync(
            GraphTickRange demand,
            GraphExecutionScope execution,
            CancellationToken cancellationToken
        )
        {
            execution.Checkpoint(cancellationToken);
            LiveCursors++;

            return ValueTask.FromResult<IGraphJourneyAvailabilityCursor>(new Cursor(this, demand, execution));
        }

        private sealed class Cursor : IGraphJourneyAvailabilityCursor
        {
            private readonly GraphTickRange _demand;
            private readonly GraphExecutionScope _execution;
            private readonly QualifiedTail _owner;

            private bool _disposed;
            private int _position;

            public Cursor(
                QualifiedTail owner,
                GraphTickRange demand,
                GraphExecutionScope execution
            )
            {
                _owner = owner;
                _demand = demand;
                _execution = execution;
                Coverage = new GraphJourneyTemporalCoverage(demand, demand.StartInclusive, false);
            }

            public GraphJourneyTemporalCoverage Coverage { get; private set; }

            public ValueTask<GraphJourneyWindowBatch?> ReadAsync(
                int maximumWindows,
                CancellationToken cancellationToken
            )
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                _execution.Checkpoint(cancellationToken);
                ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumWindows);
                _owner.ReadCalls++;
                var count = Math.Min(Math.Min(maximumWindows, _owner._rowsPerRead), _owner._windows.Length - _position);

                if (count == 0)
                {
                    Coverage = new GraphJourneyTemporalCoverage(_demand, _demand.EndExclusive, true, true);

                    return ValueTask.FromResult<GraphJourneyWindowBatch?>(null);
                }

                var batch = new GraphJourneyWindowBatch(_execution, count);

                try
                {
                    for (var index = 0; index < count; index++)
                    {
                        _execution.Checkpoint(cancellationToken);
                        var row = _owner._windows[_position++];
                        batch.Append(row.StartInclusive, row.EndExclusive);
                    }

                    var complete = _position == _owner._windows.Length;
                    Coverage = new GraphJourneyTemporalCoverage(
                        _demand,
                        complete || _owner._partialCertificate
                            ? _demand.EndExclusive
                            : _demand.StartInclusive,
                        complete,
                        complete || _owner._partialCertificate);

                    return ValueTask.FromResult<GraphJourneyWindowBatch?>(batch);
                }
                catch (Exception primary)
                {
                    GraphReadCleanup.Throw(GraphReadCleanup.Capture(batch, primary));

                    throw;
                }
            }

            public ValueTask DisposeAsync()
            {
                if (!_disposed)
                {
                    _disposed = true;
                    _owner.LiveCursors--;
                }

                return ValueTask.CompletedTask;
            }
        }
    }

    private enum TailFault
    {
        PrematureEof,
        RequestedMismatch,
        SourceError,
        OwnedReadBudget,
        OwnedCleanupBudget,
        OwnedAsyncCleanupBudget,
        SourceAndCleanup,
    }

    private sealed class TailClock : TimeProvider
    {
        internal long Ticks { get; set; }

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => Ticks;
    }

    private sealed class FailingTail : IGraphJourneyAvailabilitySource
    {
        private readonly TailClock _clock;
        private readonly TailFault _fault;

        public FailingTail(
            TailFault fault,
            TailClock clock
        )
        {
            _clock = clock;
            _fault = fault;
            SourceFailure = new InvalidOperationException("Target-tail source failed.");
            CleanupFailure = new FormatException("Target-tail cleanup failed.");
        }

        internal Exception SourceFailure { get; }

        internal Exception CleanupFailure { get; }

        internal GraphBudgetExceededException? BudgetFailure { get; private set; }

        internal int LiveCursors { get; private set; }

        internal int DisposeCalls { get; private set; }

        public bool IsUnbounded => false;

        public ValueTask<IGraphJourneyAvailabilityCursor> OpenAsync(
            GraphTickRange demand,
            GraphExecutionScope execution,
            CancellationToken cancellationToken
        )
        {
            execution.Checkpoint(cancellationToken);
            LiveCursors++;

            return ValueTask.FromResult<IGraphJourneyAvailabilityCursor>(new Cursor(this, demand, execution));
        }

        private sealed class Cursor : IGraphJourneyAvailabilityCursor
        {
            private readonly GraphTickRange _demand;
            private readonly GraphExecutionScope _execution;
            private readonly FailingTail _owner;
            private bool _disposed;

            internal Cursor(
                FailingTail owner,
                GraphTickRange demand,
                GraphExecutionScope execution
            )
            {
                _owner = owner;
                _demand = demand;
                _execution = execution;
                var requested = owner._fault is TailFault.RequestedMismatch
                    ? new GraphTickRange(0, demand.EndExclusive)
                    : demand;

                Coverage = new GraphJourneyTemporalCoverage(requested, requested.StartInclusive, false);
            }

            public GraphJourneyTemporalCoverage Coverage { get; private set; }

            public ValueTask<GraphJourneyWindowBatch?> ReadAsync(
                int maximumWindows,
                CancellationToken cancellationToken
            )
            {
                _execution.Checkpoint(cancellationToken);
                ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumWindows);

                if (_owner._fault is TailFault.SourceError or TailFault.SourceAndCleanup)
                {
                    throw _owner.SourceFailure;
                }

                if (_owner._fault is TailFault.OwnedReadBudget)
                {
                    return ExpireRead(cancellationToken);
                }

                if (_owner._fault is not TailFault.PrematureEof)
                {
                    Coverage = new GraphJourneyTemporalCoverage(_demand, _demand.EndExclusive, true, true);
                }

                return ValueTask.FromResult<GraphJourneyWindowBatch?>(null);
            }

            public ValueTask DisposeAsync()
            {
                if (_disposed)
                {
                    return ValueTask.CompletedTask;
                }

                _disposed = true;
                _owner.LiveCursors--;
                _owner.DisposeCalls++;

                if (_owner._fault is TailFault.SourceAndCleanup)
                {
                    throw _owner.CleanupFailure;
                }

                if (_owner._fault is TailFault.OwnedCleanupBudget)
                {
                    return ExpireCleanup();
                }

                return _owner._fault is TailFault.OwnedAsyncCleanupBudget
                    ? ExpireCleanupAfterYieldAsync()
                    : ValueTask.CompletedTask;
            }

            private ValueTask<GraphJourneyWindowBatch?> ExpireRead(
                CancellationToken cancellationToken
            )
            {
                _owner._clock.Ticks = 1;

                try
                {
                    _execution.Checkpoint(cancellationToken);
                }
                catch (GraphBudgetExceededException failure)
                {
                    _owner.BudgetFailure = failure;

                    throw;
                }

                throw new InvalidOperationException("The actual target-tail read budget did not expire.");
            }

            private ValueTask ExpireCleanup()
            {
                _owner._clock.Ticks = 1;

                try
                {
                    _execution.Checkpoint(TestContext.Current.CancellationToken);
                }
                catch (GraphBudgetExceededException failure)
                {
                    _owner.BudgetFailure = failure;

                    throw;
                }

                throw new InvalidOperationException("The actual target-tail cleanup budget did not expire.");
            }

            private async ValueTask ExpireCleanupAfterYieldAsync()
            {
                await Task.Yield();
                await ExpireCleanup();
            }
        }
    }

    private sealed class IncompleteTail : IGraphJourneyAvailabilitySource
    {
        public bool IsUnbounded => false;

        public ValueTask<IGraphJourneyAvailabilityCursor> OpenAsync(
            GraphTickRange demand,
            GraphExecutionScope execution,
            CancellationToken cancellationToken
        ) => ValueTask.FromResult<IGraphJourneyAvailabilityCursor>(new Cursor(demand, execution));

        private sealed class Cursor : IGraphJourneyAvailabilityCursor
        {
            private readonly GraphTickRange _demand;
            private readonly GraphExecutionScope _execution;

            public Cursor(
                GraphTickRange demand,
                GraphExecutionScope execution
            )
            {
                _demand = demand;
                _execution = execution;
                Coverage = new GraphJourneyTemporalCoverage(demand, demand.StartInclusive, false);
            }

            public GraphJourneyTemporalCoverage Coverage { get; private set; }

            public ValueTask<GraphJourneyWindowBatch?> ReadAsync(
                int maximumWindows,
                CancellationToken cancellationToken
            )
            {
                _execution.Checkpoint(cancellationToken);
                ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumWindows);
                var batch = new GraphJourneyWindowBatch(_execution, 1);

                try
                {
                    batch.Append(null, GraphTickRange.MaximumExclusive);
                    Coverage = new GraphJourneyTemporalCoverage(_demand, _demand.EndExclusive, false, true);

                    return ValueTask.FromResult<GraphJourneyWindowBatch?>(batch);
                }
                catch (Exception primary)
                {
                    GraphReadCleanup.Throw(GraphReadCleanup.Capture(batch, primary));

                    throw;
                }
            }

            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }

    private sealed class TargetProbe : IGraphJourneyAvailabilitySource
    {
        internal int OpenCalls { get; private set; }

        internal GraphTickRange LastDemand { get; private set; }

        public bool IsUnbounded => false;

        public ValueTask<IGraphJourneyAvailabilityCursor> OpenAsync(
            GraphTickRange demand,
            GraphExecutionScope execution,
            CancellationToken cancellationToken
        )
        {
            execution.Checkpoint(cancellationToken);
            OpenCalls++;
            LastDemand = demand;

            return ValueTask.FromResult<IGraphJourneyAvailabilityCursor>(new Cursor(demand, execution));
        }

        private sealed class Cursor : IGraphJourneyAvailabilityCursor
        {
            private readonly GraphTickRange _demand;
            private readonly GraphExecutionScope _execution;

            public Cursor(
                GraphTickRange demand,
                GraphExecutionScope execution
            )
            {
                _demand = demand;
                _execution = execution;
            }

            public GraphJourneyTemporalCoverage Coverage => new(_demand, _demand.EndExclusive, true);

            public ValueTask<GraphJourneyWindowBatch?> ReadAsync(
                int maximumWindows,
                CancellationToken cancellationToken
            )
            {
                _execution.Checkpoint(cancellationToken);
                ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumWindows);

                return ValueTask.FromResult<GraphJourneyWindowBatch?>(null);
            }

            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }
}
