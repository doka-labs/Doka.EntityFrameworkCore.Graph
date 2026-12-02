namespace Doka.Graph.Tests;

public sealed partial class GraphKdIndexTests
{
    [Fact]
    public void WithinRadius_MinimumSubnormalRadius_IsInclusiveAndDoesNotAdmitTwiceTheRadius()
    {
        // Arrange
        var index = Create(1, [Point(1, double.Epsilon * 2), Point(2, double.Epsilon)]);

        // Act
        var matches = index.WithinRadius([0], double.Epsilon, CancellationToken.None);

        // Assert
        Assert.Equal(
            2,
            Assert.Single(matches)
                .Node.Key);

        Assert.Equal(double.Epsilon, matches[0].Distance);
    }
}
