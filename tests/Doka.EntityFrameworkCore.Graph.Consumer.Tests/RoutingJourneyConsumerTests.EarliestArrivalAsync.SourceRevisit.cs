namespace Doka.Graph.Consumer.Tests;

public sealed partial class RoutingJourneyConsumerTests
{
    /// <summary>Charges transfers and cumulative waiting after a source revisit.</summary>
    [Theory]
    [MemberData(nameof(PublicMutationContractTests.Targets), MemberType = typeof(PublicMutationContractTests))]
    public async Task EarliestArrivalAsync_SourceRevisit_RetainsCumulativeWaitAndAppliesOrdinaryTransferRules(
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
            RoutingConsumerSeed.Link(11, 1, 2, seconds: 5),
            RoutingConsumerSeed.Link(12, 2, 1, seconds: 5),
            RoutingConsumerSeed.Link(13, 1, 4, seconds: 0));

        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var stops = await host
            .Stops
            .Where(row => row.Id == 1 || row.Id == 2)
            .ToListAsync(cancellationToken);

        // WHY: Only tracked stop properties change; traverse the local list by index before saving those changes.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < stops.Count; index++)
        {
            var stop = stops[index];

            stop.MinimumTransfer = TimeSpan.FromSeconds(5);
        }

        await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, cancellationToken);
        host.ChangeTracker.Clear();
        await RoutingConsumerSeed
            .Writer(host)
            .Edge(13)
            .Availability
            .ReplaceAsync(
                RoutingConsumerSeed.Windows(epoch.AddSeconds(20), epoch.AddSeconds(21)),
                cancellationToken);

        var acceptedQuery = RoutingConsumerSeed
            .Journey(
                host,
                waiting: JourneyWaiting.Allow(TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(10)))
            .DepartAt(epoch)
            .ArrivalNoLaterThan(epoch.AddSeconds(20));

        var rejectedQuery = RoutingConsumerSeed
            .Journey(
                host,
                waiting: JourneyWaiting.Allow(TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(9)))
            .DepartAt(epoch)
            .ArrivalNoLaterThan(epoch.AddSeconds(20));

        // Act
        var accepted = await acceptedQuery.EarliestArrivalAsync(cancellationToken);
        var rejected = await rejectedQuery.ExistsAsync(cancellationToken);

        // Assert
        var acceptedJourney = Assert.IsType<GraphJourney<long, long, long>>(accepted.Journey);
        Assert.Equal(new long[] { 11, 12, 13 }, acceptedJourney.Select(step => step.Edge.Key));
        Assert.Equal(epoch, acceptedJourney.FirstDepartureUtc);
        Assert.Equal(epoch.AddSeconds(20), acceptedJourney.ArrivalUtc);
        Assert.Equal(TimeSpan.FromSeconds(10), acceptedJourney.TotalWaiting);
        Assert.Equal(TimeSpan.FromSeconds(5), acceptedJourney[1].Waiting);
        Assert.Equal(TimeSpan.FromSeconds(5), acceptedJourney[2].Waiting);
        Assert.False(rejected);
    }
}
