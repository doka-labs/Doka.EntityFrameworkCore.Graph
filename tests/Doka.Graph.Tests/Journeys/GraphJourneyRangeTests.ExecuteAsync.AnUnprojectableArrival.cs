namespace Doka.Graph.Tests;

public sealed partial class GraphJourneyRangeTests
{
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
}
