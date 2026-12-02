namespace Doka.Graph.Tests;

public sealed partial class GraphJourneyAcceptanceTests
{
    /// <summary>Checks GX-PROFILE-EQUAL-OVERLAP with actual profile preparation and a real terminal consumer.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(15)]
    public async Task RequireCoverage_EqualRedundantRawProfileSections_AreValid(
        int reductions
    )
    {
        // Arrange
        var profile = GraphDurationProfile.Create(
        [
            new GraphDurationSection.Constant(new GraphTimeWindow(Utc(0), Utc(20)), TimeSpan.FromTicks(2)),
            new GraphDurationSection.Constant(new GraphTimeWindow(Utc(5), Utc(10)), TimeSpan.FromTicks(2)),
        ]);

        var windows = GraphWindowSet.Create([new GraphTimeWindow(Utc(0), Utc(20))]);
        var duration = new GraphDurationProfileSource(profile);
        var availability = new JourneyLiteralAvailability([new GraphJourneyTemporalRange(0, 20)]);
        var source = new GraphJourneyReadSourceFixture<string>(
            [Node("A"), Node("B")],
            [new JourneyTestEdge<string>(11, "A", "B", DurationSource: duration, Availability: availability)]);

        var traversal = Engine(source, (GraphJourneyReduction)reductions);
        var request = CreateRequest(start: 7);

        // Act
        var qualified = profile.RequireCoverage(windows);
        var actual = await traversal.ExecuteAsync(
            "A",
            "B",
            request,
            direction: GraphTraversalDirection.Forward,
            options: null,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Same(profile, qualified);
        Assert.True(actual.Exists);
        var journey = Assert.IsType<GraphJourney<string, string, int>>(actual.Journey);
        Assert.Equal(9, journey.ArrivalUtc.Ticks);
        Assert.Equal(2, journey.Duration.Ticks);
        Assert.Single(journey);
        Assert.Equal(0, availability.LiveCursors);
        AssertReleased(source);
    }
}
