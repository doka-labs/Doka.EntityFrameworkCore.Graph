namespace Doka.Graph.Tests;

public sealed partial class GraphKdIndexTests
{
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(7)]
    public void Select_Searches_MatchIndependentIntegerDistanceReference(
        int dimensions
    )
    {
        // Arrange
        var points = Generate(dimensions, 121);
        var index = Create(dimensions, points);
        var origin = new double[dimensions];
        var lower = new double[dimensions];
        var upper = new double[dimensions];
        Array.Fill(lower, -3d);
        Array.Fill(upper, 5d);
        var expectedNearest = points
            .OrderBy(point => IntegerDistance(point.Coordinates.Span))
            .ThenBy(point => point.Node.Key)
            .Take(13)
            .Select(point => point.Node.Key)
            .ToArray();

        var expectedRadius = points
            .Where(point => IntegerDistance(point.Coordinates.Span) <= 81)
            .OrderBy(point => IntegerDistance(point.Coordinates.Span))
            .ThenBy(point => point.Node.Key)
            .Select(point => point.Node.Key)
            .ToArray();

        var expectedRange = points
            .Where(point => InBox(point.Coordinates.Span, lower, upper))
            .OrderBy(point => point.Node.Key)
            .Select(point => point.Node.Key)
            .ToArray();

        // Act
        var nearest = index
            .Nearest(origin, 13, CancellationToken.None)
            .Select(match => match.Node.Key)
            .ToArray();

        var radius = index
            .WithinRadius(origin, 9, CancellationToken.None)
            .Select(match => match.Node.Key)
            .ToArray();

        var range = index
            .WithinRange(lower, upper, CancellationToken.None)
            .Select(match => match.Node.Key)
            .ToArray();

        var streamedRadius = index
            .EnumerateRadius(origin, 9, new GraphQueryOptions(), CancellationToken.None)
            .Select(match => match.Node.Key)
            .ToArray();

        var streamedRange = index
            .EnumerateRange(lower, upper, new GraphQueryOptions(), CancellationToken.None)
            .Select(match => match.Node.Key)
            .ToArray();

        // Assert
        Assert.Equal(expectedNearest, nearest);
        Assert.Equal(expectedRadius, radius);
        Assert.Equal(expectedRange, range);
        Assert.Equal(expectedRadius, streamedRadius);
        Assert.Equal(expectedRange, streamedRange);
    }
}
