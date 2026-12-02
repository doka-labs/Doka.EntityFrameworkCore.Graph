namespace Doka.Graph.Tests;

public sealed partial class GraphDurationProfileTests
{
    [Fact]
    public void GetDuration_AValidWideDuration_IsKeptUntilItsExplicitNativeProjection()
    {
        // Arrange
        GraphDurationSection[] input = [GraphDurationTestFixtures.Affine(0, 2, long.MaxValue, 0, 1, 1)];
        var profile = GraphDurationProfile.Create(input);
        var exact = profile.GetExactDurationTicks(1);

        // Act
        var error = Record.Exception(() => profile.GetDuration(GraphDurationTestFixtures.Utc(1)));

        // Assert
        Assert.Equal((Int128)long.MaxValue + 1, exact);
        var failure = Assert.IsType<GraphDurationException>(error);
        Assert.Equal(GraphDurationFailureReason.NotRepresentable, failure.DurationReason);
    }

    [Fact]
    public void GetDuration_ADefinedGap_DoesNotAcquireAnImplicitZeroDuration()
    {
        // Arrange
        var profile = GraphDurationProfile.Create([GraphDurationTestFixtures.Constant(0, 1, 0)]);

        // Act
        var error = Record.Exception(() => profile.GetDuration(GraphDurationTestFixtures.Utc(1)));

        // Assert
        var failure = Assert.IsType<GraphDurationException>(error);
        Assert.Equal(GraphDurationFailureReason.MissingDuration, failure.DurationReason);
    }
}
