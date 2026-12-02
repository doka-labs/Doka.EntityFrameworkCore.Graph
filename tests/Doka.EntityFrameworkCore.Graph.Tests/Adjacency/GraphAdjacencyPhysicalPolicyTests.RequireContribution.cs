namespace Doka.EntityFrameworkCore.Graph.Tests.Adjacency;

public sealed partial class GraphAdjacencyPhysicalPolicyTests
{
    [Theory]
    [InlineData(false, 2, 3U)]
    [InlineData(true, 1, 1U)]
    [InlineData(true, 2, 1U)]
    public void RequireContribution_Contribution_RequiresOwnerAndEveryDistinctOrientation(
        bool owner,
        int count,
        uint orientations
    )
    {
        // Arrange
        var evidence = new GraphAdjacencyContributionEvidence(owner, count, orientations);

        // Act
        var captured = Record.Exception(() => GraphAdjacencyMaintenance.RequireContribution(evidence, 2));

        // Assert
        var failure = Assert.IsType<GraphMutationRejectedException>(captured);

        Assert.Equal(GraphMutationRejectionReason.StateInvariantViolation, failure.Reason);
    }
}
