namespace Doka.EntityFrameworkCore.Graph.Tests;

/// <summary>Checks the durable column contract without depending on coordinate ordinals.</summary>
public sealed class GraphOnlineCoordinateTests
{
    [Theory]
    [InlineData((int)GraphAdjacencyOnlineCoordinate.Token, "OnlineToken")]
    [InlineData((int)GraphAdjacencyOnlineCoordinate.Generation, "OnlineGeneration")]
    [InlineData((int)GraphAdjacencyOnlineCoordinate.PreviousGeneration, "OnlinePreviousGeneration")]
    [InlineData((int)GraphAdjacencyOnlineCoordinate.Phase, "OnlinePhase")]
    [InlineData((int)GraphAdjacencyOnlineCoordinate.Revision, "OnlineRevision")]
    [InlineData((int)GraphAdjacencyOnlineCoordinate.ActiveGeneration, "ActiveGeneration")]
    [InlineData((int)GraphAdjacencyOnlineCoordinate.TargetGeneration, "TargetGeneration")]
    public void CoordinateRetainsItsPersistedColumn(
        int coordinate,
        string expected
    )
    {
        // Arrange
        var value = (GraphAdjacencyOnlineCoordinate)coordinate;

        // Act
        var actual = GraphAdjacencyOnlineState.ColumnName(value);

        // Assert
        Assert.Equal(expected, actual);
        Assert.Equal(7, GraphAdjacencyOnlineState.ColumnCount);
    }

    [Fact]
    public void UnknownCoordinateHasNoPersistedColumn()
    {
        // Arrange
        const GraphAdjacencyOnlineCoordinate coordinate = (GraphAdjacencyOnlineCoordinate)int.MaxValue;

        // Act
        var failure = Assert.Throws<ArgumentOutOfRangeException>(() =>
            GraphAdjacencyOnlineState.ColumnName(coordinate));

        // Assert
        Assert.Equal("coordinate", failure.ParamName);
    }
}
