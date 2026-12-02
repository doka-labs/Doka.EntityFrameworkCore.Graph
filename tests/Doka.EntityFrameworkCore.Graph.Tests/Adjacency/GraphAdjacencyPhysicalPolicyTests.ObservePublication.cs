namespace Doka.EntityFrameworkCore.Graph.Tests.Adjacency;

public sealed partial class GraphAdjacencyPhysicalPolicyTests
{
    [Theory]
    [InlineData(0, (int)GraphAdjacencyEffectProof.ExactProtectedStatement, false)]
    [InlineData(1, (int)GraphAdjacencyEffectProof.ExactProtectedStatement, true)]
    [InlineData(0, (int)GraphAdjacencyEffectProof.Readback, true)]
    [InlineData(1, (int)GraphAdjacencyEffectProof.Unproven, false)]
    public void ObservePublication_ActualPublicationEvidence_CannotBeReplacedByAffectedCounts(
        int inserted,
        int proofValue,
        bool accepted
    )
    {
        // Arrange
        var evidence = default(GraphAdjacencyContributionEvidence);

        // Act
        var failure = Record.Exception(() => evidence = GraphAdjacencyMaintenance.ObservePublication(
            evidence,
            new GraphAdjacencyPublishedRow(inserted, (GraphAdjacencyEffectProof)proofValue),
            null,
            2));

        // Assert
        Assert.Equal(accepted, failure is null && evidence.Owner);
    }
}
