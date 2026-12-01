namespace Doka.Graph.Tests;

public sealed partial class GraphJourneyContractTests
{
    [Fact]
    public void Constructor_RequestInterpretation_PreservesRequestTicksAndUsesTheExistingPolicyOnce()
    {
        // Arrange
        var conversions = 0;
        var policy = new GraphTimePolicy(
            GraphTimePrecision.Microseconds,
            GraphTimePrecisionLoss.Reject,
            value =>
            {
                conversions++;

                return Utc(value.Ticks + 100);
            });

        // Act
        var request = new GraphJourneyRequest(
            new DateTime(5, DateTimeKind.Unspecified),
            GraphJourneyStartMode.AtOrAfter,
            GraphJourneyWaitMode.Forbidden,
            GraphJourneyObjective.Fastest,
            maximumWaitPerVisit: TimeSpan.Zero,
            latestFirstDeparture: new DateTime(8, DateTimeKind.Local),
            latestArrival: new DateTime(10, DateTimeKind.Unspecified),
            timePolicy: policy);

        // Assert
        Assert.Equal(Utc(105), request.ReferenceTimeUtc);
        Assert.Equal(Utc(108), request.LatestFirstDepartureUtc);
        Assert.Equal(Utc(110), request.LatestArrivalUtc);
        Assert.Equal(TimeSpan.Zero, request.MaximumWaitPerVisit);
        Assert.Null(request.MaximumTotalWait);
        Assert.Equal(GraphJourneyWaitMode.Forbidden, request.WaitMode);
        Assert.Equal(GraphJourneyStartMode.AtOrAfter, request.StartMode);
        Assert.Equal(GraphJourneyObjective.Fastest, request.Objective);
        Assert.Equal(3, conversions);
    }

    [Theory]
    [InlineData(GraphJourneyObjective.Existence, false)]
    [InlineData(GraphJourneyObjective.Any, false)]
    [InlineData(GraphJourneyObjective.EarliestArrival, true)]
    [InlineData(GraphJourneyObjective.Fastest, true)]
    public void Constructor_ACompletedWitness_IsLabeledOnlyWithItsActuallyRequestedProof(
        GraphJourneyObjective objective,
        bool optimal
    )
    {
        // Arrange
        var journey = Witness();

        // Act
        var result = new GraphJourneyResult<string, string, int>(objective, true, journey);

        // Assert
        Assert.Equal(objective, result.Objective);
        Assert.Equal(GraphJourneyOutcome.Found, result.Outcome);
        Assert.Same(journey, result.Journey);
        Assert.True(result.Exists);
        Assert.Equal(optimal, result.IsOptimal);
    }

    [Fact]
    public void Constructor_Existence_CanCompleteWithoutMandatoryWitnessReconstruction()
    {
        // Arrange
        const GraphJourneyObjective objective = GraphJourneyObjective.Existence;

        // Act
        var result = new GraphJourneyResult<string, string, int>(objective, true);

        // Assert
        Assert.True(result.Exists);
        Assert.Null(result.Journey);
        Assert.False(result.IsOptimal);
    }

    [Fact]
    public void Constructor_IncompleteExploration_RetainsOnlyACompleteValidIncumbentWithoutClaimingOptimality()
    {
        // Arrange
        var incumbent = Witness();

        // Act
        var exploration = new GraphJourneyExploration<string, string, int>(
            null,
            GraphStopReason.TransitionLimit,
            incumbent);

        // Assert
        Assert.False(exploration.IsComplete);
        Assert.Null(exploration.Result);
        Assert.Same(incumbent, exploration.Incumbent);
        Assert.Equal(GraphStopReason.TransitionLimit, exploration.StopReason);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Constructor_CompleteAndIncompleteProofChannels_CannotBeInterchanged(
        bool completed
    )
    {
        // Arrange
        var result = new GraphJourneyResult<string, string, int>(GraphJourneyObjective.Any, false);

        // Act
        var error = Record.Exception(() => new GraphJourneyExploration<string, string, int>(
            completed
                ? null
                : result,
            completed
                ? GraphStopReason.Completed
                : GraphStopReason.RetainedStateLimit));

        // Assert
        Assert.IsType<ArgumentException>(error);
    }

    [Theory]
    [InlineData(GraphJourneyFailureReason.ArrivalNotRepresentable)]
    [InlineData(GraphJourneyFailureReason.WitnessNotRepresentable)]
    public void Constructor_JourneyRangeErrors_PreserveTheirPreciseReasonAndDoNotReplaceDurationErrors(
        GraphJourneyFailureReason reason
    )
    {
        // Arrange
        var duration = new GraphDurationException(GraphDurationFailureReason.NotRepresentable);

        // Act
        var journey = new GraphJourneyException(reason);

        // Assert
        Assert.Equal(GraphErrorCode.ResultNotRepresentable, journey.Code);
        Assert.Equal(reason, journey.JourneyReason);
        Assert.Equal(GraphErrorCode.ResultNotRepresentable, duration.Code);
    }

    [Fact]
    public void Constructor_TrueFiniteKAndLargerFiniteBounds_AreNeverReconstructedAsInfinity()
    {
        // Arrange
        var k = (BigInteger)DateTime.MaxValue.Ticks + 1;
        var beyond = k * k;

        // Act
        var finite = new GraphJourneyTemporalRange(null, k);
        var extended = new GraphJourneyTemporalRange(-beyond, beyond);
        var infinite = new GraphJourneyTemporalRange(null, null);

        // Assert
        Assert.False(finite.IsUnbounded);
        Assert.Equal(k, finite.EndExclusive);
        Assert.True(finite.Contains(k - 1));
        Assert.False(finite.Contains(k));
        Assert.True(infinite.Contains(k));
        Assert.True(infinite.IsUnbounded);
        Assert.Equal(beyond, extended.EndExclusive);
        Assert.Equal(-beyond, extended.StartInclusive);
    }

    [Fact]
    public void Constructor_DemandCompletionAndGlobalSourceExhaustion_AreDistinctProofs()
    {
        // Arrange
        var demand = new GraphTickRange(3, 10);

        // Act
        var covered = new GraphJourneyTemporalCoverage(demand, 10, true);
        var incomplete = new GraphJourneyTemporalCoverage(demand, 5, false, true);
        var invalid = Record.Exception(() => new GraphJourneyTemporalCoverage(demand, 5, true));

        // Assert
        Assert.True(covered.IsComplete);
        Assert.False(covered.IsSourceExhausted);
        Assert.False(incomplete.IsComplete);
        Assert.True(incomplete.IsSourceExhausted);
        Assert.Equal(5, incomplete.ProvenUntilExclusive);
        Assert.IsType<ArgumentException>(invalid);
    }
}
