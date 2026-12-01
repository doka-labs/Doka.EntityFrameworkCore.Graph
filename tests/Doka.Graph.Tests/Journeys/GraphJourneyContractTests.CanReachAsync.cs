namespace Doka.Graph.Tests;

public sealed partial class GraphJourneyContractTests
{
    [Fact]
    public async Task CanReachAsync_StructuralSearch_DoesNotConsumeOptionalEmptyAvailabilityOrInvalidDurationData()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var availability = new JourneyLiteralAvailability([]);
        var source = new GraphJourneyReadSourceFixture<string>(
            [Node("S"), Node("T", availability)],
            [new JourneyTestEdge<string>(11, "S", "T", TimeSpan.FromTicks(-1), Availability: availability)]);

        var traversal = new GraphTraversal<string, string, int>(source);

        // Act
        var reachable = await traversal.CanReachAsync(
            "S",
            "T",
            direction: GraphTraversalDirection.Forward,
            options: null,
            cancellationToken: cancellationToken);

        // Assert
        Assert.True(reachable);
        Assert.Equal(0, source.JourneyInspectCalls);
        Assert.Equal(0, source.JourneyOpenCalls);
        Assert.Equal(0, source.JourneyReadCalls);
        Assert.Equal(0, availability.OpenCalls);
    }
}
