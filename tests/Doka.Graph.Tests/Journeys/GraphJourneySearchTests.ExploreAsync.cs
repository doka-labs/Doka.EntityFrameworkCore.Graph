namespace Doka.Graph.Tests;

public sealed partial class GraphJourneySearchTests
{
    [Theory]
    [InlineData(1, false)]
    [InlineData(2, true)]
    public async Task ExploreAsync_ACheaperFuturePiece_RemainsAProofObligationAcrossTheAllowedOrdinaryPrerequisite(
        long work,
        bool complete
    )
    {
        // Arrange
        var maximum = DateTime.MaxValue.Ticks;
        var target = new JourneyLiteralAvailability(
        [
            new GraphJourneyTemporalRange(0, 101),
            new GraphJourneyTemporalRange((BigInteger)maximum + 1, (BigInteger)maximum + 11),
        ]);

        var duration = new JourneyLiteralDurations(
        [
            new GraphDurationContribution(
                new GraphJourneyTemporalRange(0, 2),
                new GraphDurationFunction(100, maximum - 100, 1),
                0),
            new GraphDurationContribution(new GraphJourneyTemporalRange(2, 3), new GraphDurationFunction(0, 0, 1), 2),
        ]);

        var source = new GraphJourneyReadSourceFixture<string>(
            [
                Node("S"),
                GraphJourneyReadSourceFixture<string>.Node("T", target),
            ],
            [
                new JourneyTestEdge<string>(
                    11,
                    "S",
                    "T",
                    DurationSource: duration,
                    Availability: new JourneyLiteralAvailability([new GraphJourneyTemporalRange(0, 3)])),
            ]);

        var request = Request(GraphJourneyObjective.EarliestArrival);

        // Act
        var result =
            await new GraphJourneyTraversal<string, string, int>(source, reductions: GraphJourneyReduction.None)
                .ExploreAsync(
                    "S",
                    "T",
                    request,
                    options: new GraphQueryOptions
                    {
                        MaxExaminedTransitions = work,
                        MaxRetainedSearchStates = 512,
                    },
                    direction: GraphTraversalDirection.Forward,
                    cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(complete, result.IsComplete);
        Assert.Equal(work, source.LastExecution!.ExaminedTransitions);
        Assert.Equal(0, source.LastExecution.RetainedRecords);
        Assert.Equal(0, target.LiveCursors);
        Assert.Equal(0, duration.LiveCursors);
        Assert.Equal(work, target.OpenCalls);

        if (complete)
        {
            Assert.NotNull(result.Result);
            Assert.NotNull(result.Result.Journey);
            Assert.Equal(2, result.Result.Journey.ArrivalUtc.Ticks);
            Assert.Equal(2, result.Result.Journey.FirstDepartureUtc?.Ticks);
            Assert.Equal(TimeSpan.Zero, result.Result.Journey.Duration);
        }
        else
        {
            Assert.Null(result.Result);
            Assert.Equal(GraphStopReason.TransitionLimit, result.StopReason);
        }
    }

    [Theory]
    [InlineData(false, 1, true)]
    [InlineData(true, 1, false)]
    [InlineData(true, 2, true)]
    public async Task ExploreAsync_APreparedTargetInterval_CompetesWithTheActualUnorderedResidualSourceBound(
        bool reversed,
        long work,
        bool complete
    )
    {
        // Arrange
        GraphJourneyTemporalRange[] windows = reversed
            ? [new GraphJourneyTemporalRange(3, 4), new GraphJourneyTemporalRange(1, 2)]
            : [new GraphJourneyTemporalRange(1, 2), new GraphJourneyTemporalRange(3, 4)];

        var availability = new JourneyLiteralAvailability(windows);
        var source = new GraphJourneyReadSourceFixture<string>(
            [
                Node("S"),
                GraphJourneyReadSourceFixture<string>.Node("T", availability),
            ],
            [
                new JourneyTestEdge<string>(
                    11,
                    "S",
                    "T",
                    TimeSpan.Zero,
                    Availability: new JourneyLiteralAvailability([new GraphJourneyTemporalRange(0, 4)])),
            ]);

        var request = Request(GraphJourneyObjective.EarliestArrival);

        // Act
        var result =
            await new GraphJourneyTraversal<string, string, int>(source, reductions: GraphJourneyReduction.None)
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
        Assert.Equal(0, source.LastExecution!.RetainedRecords);
        Assert.Equal(0, source.LiveJourneyCursors);
        Assert.Equal(0, availability.LiveCursors);
        Assert.Equal(work, source.LastExecution.ExaminedTransitions);
        Assert.Equal(complete, result.IsComplete);

        if (complete)
        {
            Assert.NotNull(result.Result);
            Assert.True(result.Result.IsOptimal);
            Assert.NotNull(result.Result.Journey);
            var journeyStep = Assert.Single(result.Result.Journey);
            Assert.Equal(1, result.Result.Journey.ArrivalUtc.Ticks);
            Assert.Equal(1, result.Result.Journey.FirstDepartureUtc?.Ticks);
            Assert.Equal(TimeSpan.Zero, result.Result.Journey.Duration);
            Assert.Equal(11, journeyStep.Edge.Key);
        }
        else
        {
            Assert.Null(result.Result);
            Assert.Equal(GraphStopReason.TransitionLimit, result.StopReason);
        }
    }
}
