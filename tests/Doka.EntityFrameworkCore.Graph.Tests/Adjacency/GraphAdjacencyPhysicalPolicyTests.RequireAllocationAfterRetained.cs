namespace Doka.EntityFrameworkCore.Graph.Tests.Adjacency;

public sealed partial class GraphAdjacencyPhysicalPolicyTests
{
    [Theory]
    [InlineData(3UL)]
    [InlineData(4UL)]
    public void RequireAllocationAfterRetained_GenerationAllocation_CannotReuseOrPrecedeRetainedIdentity(
        ulong retained
    )
    {
        // Arrange
        const ulong allocation = 3;

        // Act
        var failure = Record.Exception(() =>
            GraphAdjacencyMaintenance.RequireAllocationAfterRetained(retained, allocation));

        // Assert
        Assert.IsType<GraphMutationRejectedException>(failure);
    }
}
