namespace Doka.EntityFrameworkCore.Graph.Tests.Adjacency;

public sealed partial class GraphAdjacencyPhysicalPolicyTests
{
    [Theory]
    [InlineData(0UL, 10UL)]
    [InlineData(10UL, 10UL)]
    [InlineData(18446744073709551615UL, 18446744073709551615UL)]
    public void GraphAdjacencyPhysicalPolicy_GenerationCounter_RejectsZeroAndActualProviderExhaustion(
        ulong next,
        ulong maximum
    )
    {
        // Arrange
        void Validate() => GraphAdjacencyMaintenance.RequireGenerationCounter(next, maximum);

        // Act
        var failure = Record.Exception(Validate);

        // Assert
        Assert.IsType<GraphMutationRejectedException>(failure);
    }
}
