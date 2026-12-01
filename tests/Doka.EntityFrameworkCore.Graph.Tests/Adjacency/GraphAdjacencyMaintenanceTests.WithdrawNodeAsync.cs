namespace Doka.EntityFrameworkCore.Graph.Tests.Adjacency;

public sealed partial class GraphAdjacencyMaintenanceTests
{
    /// <summary>Verifies retiring node loses both incident directions before its map.</summary>
    [Theory]
    [InlineData(null, 3)]
    [InlineData("FromNode", 1)]
    [InlineData("ToNode", 2)]
    public async Task WithdrawNodeAsync_RetiringNodeLosesBothIncidentDirectionsBeforeIts_Map(
        string? failureAt,
        int entered
    )
    {
        // Arrange
        var probe = new Probe
        {
            FailureAt = failureAt,
            Failure = new InvalidOperationException(),
        };

        // Act
        var error = await Record.ExceptionAsync(async () => await GraphAdjacencyMaintenance.WithdrawNodeAsync(
            new NodeAdapter(probe),
            17,
            CancellationToken.None));

        // Assert
        Assert.Equal(entered, probe.Calls.Count);
        Assert.Equal(
            failureAt ?? "node-map",
            probe.Calls[^1]);

        Assert.Same(
            failureAt is null
                ? null
                : probe.Failure,
            error);
    }
}
