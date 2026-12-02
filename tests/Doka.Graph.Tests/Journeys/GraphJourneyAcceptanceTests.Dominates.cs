namespace Doka.Graph.Tests;

public sealed partial class GraphJourneyAcceptanceTests
{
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
}
