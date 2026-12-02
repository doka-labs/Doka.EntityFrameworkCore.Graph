namespace Doka.Graph.Tests;

public sealed partial class GraphJourneyRangeTests
{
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
}
