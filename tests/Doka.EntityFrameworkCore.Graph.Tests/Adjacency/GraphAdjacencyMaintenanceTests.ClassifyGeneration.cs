namespace Doka.EntityFrameworkCore.Graph.Tests.Adjacency;

public sealed partial class GraphAdjacencyMaintenanceTests
{
    /// <summary>Verifies generation classification preserves partial and retiring boundaries.</summary>
    [Theory]
    [InlineData(1UL, null, null, (int)GraphAdjacencyGenerationParticipation.Complete)]
    [InlineData(2UL, 2UL, null, (int)GraphAdjacencyGenerationParticipation.Partial)]
    [InlineData(1UL, 2UL, null, (int)GraphAdjacencyGenerationParticipation.Complete)]
    [InlineData(1UL, null, 2UL, (int)GraphAdjacencyGenerationParticipation.Retiring)]
    [InlineData(2UL, null, 2UL, (int)GraphAdjacencyGenerationParticipation.Complete)]
    [InlineData(1UL, 1UL, 2UL, (int)GraphAdjacencyGenerationParticipation.Retiring)]
    public void ClassifyGeneration_GenerationClassification_PreservesPartialAndRetiringBoundaries(
        ulong generation,
        ulong? partial,
        ulong? cleaning,
        int expectedValue
    )
    {
        // Arrange
        var expected = (GraphAdjacencyGenerationParticipation)expectedValue;

        // Act
        var actual = GraphAdjacencyMaintenance.ClassifyGeneration(generation, partial, cleaning);

        // Assert
        Assert.Equal(expected, actual);
    }
}
