namespace Doka.Graph.Tests;

public sealed partial class GraphDurationProfileTests
{
    [Fact]
    public void Constant_Preparation_DoesNotRetainTheCallersMutableSectionArray()
    {
        // Arrange
        GraphDurationSection[] input = [GraphDurationTestFixtures.Constant(0, 2, 1)];
        var profile = GraphDurationProfile.Create(input);

        // Act
        input[0] = GraphDurationTestFixtures.Constant(0, 2, 99);

        // Assert
        Assert.Equal(TimeSpan.FromTicks(1), profile.GetDuration(GraphDurationTestFixtures.Utc(1)));
        Assert.Equal(GraphDurationTestFixtures.Window(0, 2), profile.GetWindow(0));
    }
}
