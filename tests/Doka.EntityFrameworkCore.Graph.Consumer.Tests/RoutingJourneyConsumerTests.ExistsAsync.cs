namespace Doka.Graph.Consumer.Tests;

public sealed partial class RoutingJourneyConsumerTests
{
    /// <summary>Uses explicit per-edge policy for departure-only versus whole-traversal admission.</summary>
    [Theory]
    [MemberData(nameof(PublicMutationContractTests.Targets), MemberType = typeof(PublicMutationContractTests))]
    public async Task ExistsAsync_PerEdgeAvailability_OverridesRequestDefaultAndKeepsHalfOpenEnd(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var epoch = RoutingConsumerSeed.Epoch;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeScim: false);
        await using var host = RoutingConsumerSeed.Context(database);
        await RoutingConsumerSeed.SeedAsync(
            host,
            cancellationToken,
            RoutingConsumerSeed.Link(11, 1, 2, seconds: 20),
            RoutingConsumerSeed.Link(12, 1, 4, seconds: 20, rule: GraphEdgeAvailabilityRule.Throughout));

        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var writer = RoutingConsumerSeed.Writer(host);
        await writer
            .Edge(11)
            .Availability
            .ReplaceAsync(
                RoutingConsumerSeed.Windows(epoch, epoch.AddSeconds(10)),
                cancellationToken);

        await writer
            .Edge(12)
            .Availability
            .ReplaceAsync(
                RoutingConsumerSeed.Windows(epoch, epoch.AddSeconds(10)),
                cancellationToken);

        // Act
        var departure = await RoutingConsumerSeed
            .Journey(host, target: 2)
            .DepartAt(epoch)
            .EdgeAvailability(GraphEdgeAvailabilityRule.Throughout)
            .ExistsAsync(cancellationToken);

        var throughout = await RoutingConsumerSeed
            .Journey(host)
            .DepartAt(epoch)
            .ExistsAsync(cancellationToken);

        await writer
            .Edge(12)
            .Availability
            .ExtendAsync(
                RoutingConsumerSeed.Windows(epoch.AddSeconds(10), epoch.AddSeconds(20)),
                cancellationToken);

        var inclusiveArrival = await RoutingConsumerSeed
            .Journey(host)
            .DepartAt(epoch)
            .EarliestArrivalAsync(cancellationToken);

        var excludedDeparture = await RoutingConsumerSeed
            .Journey(host)
            .DepartAt(epoch.AddSeconds(20))
            .ExistsAsync(cancellationToken);

        // Assert
        var inclusiveArrivalJourney = Assert.IsType<GraphJourney<long, long, long>>(inclusiveArrival.Journey);
        Assert.True(departure);
        Assert.False(throughout);
        Assert.Equal(epoch.AddSeconds(20), inclusiveArrivalJourney.ArrivalUtc);
        Assert.False(excludedDeparture);
    }
}
