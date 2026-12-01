namespace Doka.Graph.Tests;

public sealed partial class GraphDurationProfileTests
{
    [Fact]
    public void Create_An_EmptyOperationalDomainDoesNotConcealAnInvalidRate()
    {
        // Arrange
        GraphDurationSection[] input =
        [
            new GraphDurationSection.Affine(
                new GraphTimeWindow(null, GraphDurationTestFixtures.Utc(0)),
                TimeSpan.Zero,
                GraphDurationTestFixtures.Utc(0),
                0,
                0),
        ];

        // Act
        var error = Record.Exception(() => GraphDurationProfile.Create(input));

        // Assert
        var failure = Assert.IsType<GraphDurationException>(error);
        Assert.Equal(GraphDurationFailureReason.InvalidRate, failure.DurationReason);
    }

    [Fact]
    public void Create_PreparedRawInfinity_RemainsDifferentFromTheFiniteMaximumEndpoint()
    {
        // Arrange
        GraphDurationSection[] input =
        [
            new GraphDurationSection.Constant(
                new GraphTimeWindow(null, null),
                TimeSpan.Zero),
        ];

        // Act
        var profile = GraphDurationProfile.Create(input);

        // Assert
        Assert.Null(
            profile.GetWindow(0)
                .Start);

        Assert.Null(
            profile.GetWindow(0)
                .End);

        Assert.Equal(TimeSpan.Zero, profile.GetDuration(DateTime.SpecifyKind(DateTime.MaxValue, DateTimeKind.Utc)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Create_UnsupportedOrNullRawSections_AreClassifiedWithoutACallbackFallback(
        bool isNull
    )
    {
        // Arrange
        GraphDurationSection[] input =
        [
            isNull
                ? null!
                : new UnknownSection(GraphDurationTestFixtures.Window(0, 1)),
        ];

        // Act
        var error = Record.Exception(() => GraphDurationProfile.Create(input));

        // Assert
        var failure = Assert.IsType<GraphDurationException>(error);
        Assert.Equal(GraphDurationFailureReason.InvalidSection, failure.DurationReason);
    }
}
