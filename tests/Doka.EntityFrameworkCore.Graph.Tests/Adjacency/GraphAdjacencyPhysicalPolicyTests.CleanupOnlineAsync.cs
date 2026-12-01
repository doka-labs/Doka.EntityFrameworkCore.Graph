namespace Doka.EntityFrameworkCore.Graph.Tests.Adjacency;

public sealed partial class GraphAdjacencyPhysicalPolicyTests
{
    [Theory]
    [InlineData(-1)]
    [InlineData(65)]
    public async Task CleanupOnlineAsync_Cleanup_RejectsUnboundedNativeEffects(
        int removed
    )
    {
        // Arrange
        List<GraphAdjacencyTableRole> calls = [];

        // Act
        var capturedException = await Record.ExceptionAsync(async () =>
            await GraphAdjacencyMaintenance.CleanupOnlineAsync(
                new CleanupRows(calls, removed),
                CancellationToken.None));

        // Assert
        Assert.IsType<GraphMutationRejectedException>(capturedException);

        Assert.Equal([GraphAdjacencyTableRole.SimpleArc], calls);
    }

    [Fact]
    public async Task CleanupOnlineAsync_ExhaustedCleanupBatch_CannotDeleteOwnersInTheSamePhase()
    {
        // Arrange
        List<GraphAdjacencyTableRole> calls = [];

        // Act
        var complete = await GraphAdjacencyMaintenance.CleanupOnlineAsync(
            new CleanupRows(calls, 64),
            CancellationToken.None);

        // Assert
        Assert.False(complete);
        Assert.Equal([GraphAdjacencyTableRole.SimpleArc], calls);
    }
}
