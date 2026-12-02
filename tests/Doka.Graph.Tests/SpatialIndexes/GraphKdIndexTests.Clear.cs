namespace Doka.Graph.Tests;

public sealed partial class GraphKdIndexTests
{
    [Fact]
    public void Clear_Index_CapturesSourceCoordinatesAndCollection()
    {
        // Arrange
        double[] coordinates = [1, 2];
        var point = new GraphKdPoint<int, int>(Reference(1), coordinates);
        List<GraphKdPoint<int, int>> points = [point];
        var index = Create(2, points);

        // Act
        coordinates[0] = 999;
        points.Clear();
        var nearest = index.Nearest([1, 2], CancellationToken.None);

        // Assert
        Assert.Equal(1, index.Count);
        Assert.Equal(0d, nearest?.Distance);
        Assert.Equal(new double[] { 1, 2 }, nearest?.Coordinates.ToArray());
    }
}
