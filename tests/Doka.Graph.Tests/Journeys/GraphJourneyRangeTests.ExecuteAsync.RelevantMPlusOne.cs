namespace Doka.Graph.Tests;

public sealed partial class GraphJourneyRangeTests
{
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
}
