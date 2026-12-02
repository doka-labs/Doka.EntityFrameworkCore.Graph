namespace Doka.Graph.Tests;

public sealed partial class GraphKdIndexTests
{
    [Fact]
    public void First_RadiusStream_CanYieldBeforeInspectingEveryMatch()
    {
        // Arrange
        var points = Enumerable
            .Range(0, 4095)
            .Select(value => Point(value + 1, value))
            .ToArray();

        var index = Create(1, points);
        var options = new GraphQueryOptions { MaxExaminedTransitions = 80 };

        // Act
        var match = index
            .EnumerateRadius(new double[] { 0 }, 10000, options, CancellationToken.None)
            .First();

        // Assert
        Assert.Equal(1, match.Node.Key);
    }

    [Fact]
    public void First_RangeStream_CanYieldBeforeInspectingEveryMatch()
    {
        // Arrange
        var points = Enumerable
            .Range(0, 4095)
            .Select(value => Point(value + 1, value))
            .ToArray();

        var index = Create(1, points);
        var options = new GraphQueryOptions { MaxExaminedTransitions = 80 };

        // Act
        var match = index
            .EnumerateRange(new double[] { 0 }, new double[] { 10000 }, options, CancellationToken.None)
            .First();

        // Assert
        Assert.Equal(1, match.Node.Key);
    }
}
