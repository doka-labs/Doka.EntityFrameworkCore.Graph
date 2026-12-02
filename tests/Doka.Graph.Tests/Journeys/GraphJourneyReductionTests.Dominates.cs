namespace Doka.Graph.Tests;

public sealed partial class GraphJourneyReductionTests
{
    [Theory]
    [InlineData(0, true)]
    [InlineData(1, false)]
    [InlineData(2, false)]
    [InlineData(3, false)]
    [InlineData(4, false)]
    public void Dominates_R1_RequiresEveryRelevantParetoDimension(
        int control,
        bool expected
    )
    {
        // Arrange
        var request = new GraphJourneyRequest(
            Utc(0),
            GraphJourneyStartMode.AtOrAfter,
            GraphJourneyWaitMode.Allowed,
            GraphJourneyObjective.Fastest,
            maximumTotalWait: TimeSpan.FromTicks(5));

        var left = Witness(
            control == 4
                ? 9
                : 10,
            control == 3
                ? 0
                : 5,
            control == 1
                ? 2
                : 0,
            control == 2
                ? 4
                : 2);

        // Act
        var result = GraphJourneyDominance.Dominates(
            in left,
            10,
            5,
            1,
            3,
            request,
            GraphJourneyReduction.R1,
            false,
            true);

        // Assert
        Assert.Equal(expected, result);
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(1, false)]
    [InlineData(2, false)]
    [InlineData(3, false)]
    [InlineData(4, false)]
    [InlineData(5, false)]
    [InlineData(6, false)]
    [InlineData(7, false)]
    public void Dominates_R2_RequiresTheFullWaitWindowFirstDepartureAndHopImitationProof(
        int control,
        bool expected
    )
    {
        // Arrange
        var request = new GraphJourneyRequest(
            Utc(0),
            GraphJourneyStartMode.AtOrAfter,
            control == 1
                ? GraphJourneyWaitMode.Forbidden
                : GraphJourneyWaitMode.Allowed,
            GraphJourneyObjective.Fastest,
            maximumWaitPerVisit: control == 2
                ? TimeSpan.FromTicks(1)
                : null,
            maximumTotalWait: TimeSpan.FromTicks(5));

        var left = Witness(
            1,
            0,
            control == 6
                ? 1
                : 0,
            control == 7
                ? 4
                : 2,
            localMaximum: control == 3
                ? 1
                : null);

        // Act
        var result = GraphJourneyDominance.Dominates(
            in left,
            2,
            control == 5
                ? 1
                : 0,
            1,
            3,
            request,
            GraphJourneyReduction.R2,
            false,
            control != 4);

        // Assert
        Assert.Equal(expected, result);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Dominates_R4_RequiresItsCertificateAndRetainsElapsedHopAndWaitTradeoffs(
        bool certified
    )
    {
        // Arrange
        var request = new GraphJourneyRequest(
            Utc(0),
            GraphJourneyStartMode.AtOrAfter,
            GraphJourneyWaitMode.Allowed,
            GraphJourneyObjective.Fastest,
            maximumTotalWait: TimeSpan.FromTicks(8));

        var worseElapsed = Witness(5, 0, 0, 1);
        var worseHops = Witness(5, 4, 0, 3);
        var worseWait = Witness(5, 3, 1, 2);
        var good = Witness(5, 4, 0, 1);

        // Act
        var elapsed = GraphJourneyDominance.Dominates(
            in worseElapsed,
            6,
            5,
            1,
            2,
            request,
            GraphJourneyReduction.R4,
            certified,
            true);

        var hops = GraphJourneyDominance.Dominates(
            in worseHops,
            6,
            5,
            1,
            2,
            request,
            GraphJourneyReduction.R4,
            certified,
            true);

        var wait = GraphJourneyDominance.Dominates(
            in worseWait,
            6,
            4,
            0,
            2,
            request,
            GraphJourneyReduction.R4,
            certified,
            true);

        var dominates = GraphJourneyDominance.Dominates(
            in good,
            6,
            5,
            1,
            2,
            request,
            GraphJourneyReduction.R4,
            certified,
            true);

        // Assert
        Assert.False(elapsed);
        Assert.False(hops);
        Assert.False(wait);
        Assert.Equal(certified, dominates);
    }
}
