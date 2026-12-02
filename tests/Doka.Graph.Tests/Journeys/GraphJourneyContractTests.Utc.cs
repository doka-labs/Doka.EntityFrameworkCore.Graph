namespace Doka.Graph.Tests;

public sealed partial class GraphJourneyContractTests
{
    [Fact]
    public void Utc_IndependentDeadlines_MayPrecedeReadinessWithoutAConfigurationErrorOrHiddenHorizon()
    {
        // Arrange
        var reference = Utc(10);

        // Act
        var bounded = new GraphJourneyRequest(
            reference,
            GraphJourneyStartMode.Exact,
            GraphJourneyWaitMode.Allowed,
            GraphJourneyObjective.Any,
            latestFirstDeparture: Utc(0),
            latestArrival: Utc(9));

        var unbounded = new GraphJourneyRequest(
            reference,
            GraphJourneyStartMode.AtOrAfter,
            GraphJourneyWaitMode.Allowed,
            GraphJourneyObjective.EarliestArrival);

        // Assert
        Assert.Equal(Utc(0), bounded.LatestFirstDepartureUtc);
        Assert.Equal(Utc(9), bounded.LatestArrivalUtc);
        Assert.Null(unbounded.LatestFirstDepartureUtc);
        Assert.Null(unbounded.LatestArrivalUtc);
        Assert.Null(unbounded.MaximumWaitPerVisit);
        Assert.Null(unbounded.MaximumTotalWait);
    }

    [Theory]
    [InlineData("start")]
    [InlineData("wait")]
    [InlineData("objective")]
    [InlineData("edge")]
    public void Utc_UnknownRequestModes_AreRejectedBeforeExecution(
        string field
    )
    {
        // Arrange
        var start = field == "start"
            ? (GraphJourneyStartMode)91
            : GraphJourneyStartMode.Exact;

        var wait = field == "wait"
            ? (GraphJourneyWaitMode)91
            : GraphJourneyWaitMode.Allowed;

        var objective = field == "objective"
            ? (GraphJourneyObjective)91
            : GraphJourneyObjective.Any;

        var edge = field == "edge"
            ? (GraphEdgeAvailabilityRule)91
            : GraphEdgeAvailabilityRule.AtDeparture;

        // Act
        var error = Record.Exception(() => new GraphJourneyRequest(
            Utc(0),
            start,
            wait,
            objective,
            edgeAvailabilityRule: edge));

        // Assert
        Assert.IsType<ArgumentOutOfRangeException>(error);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Utc_Optional_WaitLimitsRejectNegativeValuesButDoNotInventNumericDefaults(
        bool total
    )
    {
        // Arrange
        var negative = TimeSpan.FromTicks(-1);

        // Act
        var error = Record.Exception(() => new GraphJourneyRequest(
            Utc(0),
            GraphJourneyStartMode.Exact,
            GraphJourneyWaitMode.Allowed,
            GraphJourneyObjective.Any,
            maximumWaitPerVisit: total
                ? null
                : negative,
            maximumTotalWait: total
                ? negative
                : null));

        // Assert
        Assert.Equal(
            total
                ? "maximumTotalWait"
                : "maximumWaitPerVisit",
            Assert.IsType<ArgumentOutOfRangeException>(error)
                .ParamName);
    }

    [Fact]
    public void Utc_ZeroEdgeWitness_HasReferenceArrivalAndNoActualDeparture()
    {
        // Arrange
        var start = new NodeReference<string, string>(new GraphReference<string>("g"), "S");

        // Act
        var journey = new GraphJourney<string, string, int>(start, Utc(10), []);

        // Assert
        Assert.Equal(start, journey.Start);
        Assert.Equal(start, journey.End);
        Assert.Equal(Utc(10), journey.ArrivalUtc);
        Assert.Null(journey.FirstDepartureUtc);
        Assert.Equal(TimeSpan.Zero, journey.Duration);
        Assert.Equal(TimeSpan.Zero, journey.InitialDelay);
        Assert.Equal(TimeSpan.Zero, journey.TotalWaiting);
        Assert.Empty(journey);
    }

    [Fact]
    public void Utc_TimedWitness_PreservesOriginalOrientationFirstDepartureAndCumulativeVisitWaiting()
    {
        // Arrange
        var graph = new GraphReference<string>("g");
        var start = new NodeReference<string, string>(graph, "S");
        var first = new GraphStep<string, string, int>(graph, "S", "B", 11, EdgeKind.Directed, false);
        var returned = new GraphStep<string, string, int>(graph, "B", "S", 12, EdgeKind.Undirected, true);
        var final = new GraphStep<string, string, int>(graph, "S", "T", 13, EdgeKind.Directed, false);

        // Act
        var journey = new GraphJourney<string, string, int>(
            start,
            Utc(0),
            [
                new GraphJourneyStep<string, string, int>(first, Utc(10), Utc(10), Utc(11)),
                new GraphJourneyStep<string, string, int>(returned, Utc(11), Utc(12), Utc(13)),
                new GraphJourneyStep<string, string, int>(final, Utc(13), Utc(15), Utc(16)),
            ]);

        // Assert
        Assert.Equal(Utc(10), journey.FirstDepartureUtc);
        Assert.Equal(Utc(16), journey.ArrivalUtc);
        Assert.Equal(TimeSpan.FromTicks(10), journey.InitialDelay);
        Assert.Equal(TimeSpan.FromTicks(6), journey.Duration);
        Assert.Equal(TimeSpan.FromTicks(3), journey.TotalWaiting);
        Assert.Equal(3, journey.Count);
        Assert.True(journey[1].IsReversed);
        Assert.Equal("B", journey[1].From.Key);
        Assert.Equal("S", journey[1].To.Key);
        Assert.Equal("S", journey[1].Edge.Source);
        Assert.Equal("B", journey[1].Edge.Target);
        Assert.Equal(12, journey[1].Edge.Key);
    }
}
