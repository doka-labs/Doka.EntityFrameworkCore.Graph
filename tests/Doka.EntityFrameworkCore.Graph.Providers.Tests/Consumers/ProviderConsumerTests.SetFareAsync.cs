namespace Doka.Graph.Providers.Tests;

public sealed partial class ProviderConsumerTests
{
    /// <summary>Public fare and closure mutations affect routing while retaining the original closed link.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task SetFareAsync_RoutingServiceMutatesFaresAnd_WithdrawsAvailabilityWithoutDeletingLinks(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var host = database.CreateContext<RoutingGraphContext>(options => new RoutingGraphContext(options));
        await SeedRoutingAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        var service = new RoutingService(host);

        // Act
        var fare = await service.SetFareAsync(13, 0.2m, cancellationToken);
        var closure = await service.CloseAsync(
            11,
            GraphWindowSet.Create([new GraphTimeWindow(null, null)]),
            cancellationToken);

        var cheapest = await service.CheapestAsync(1, 4, s_epoch, cancellationToken);
        var earliest = await service.EarliestAsync(
            1,
            4,
            s_epoch,
            s_epoch,
            s_epoch.AddMinutes(1),
            null,
            null,
            cancellationToken);

        var original = await host
            .Links
            .AsNoTracking()
            .SingleAsync(link => link.Id == 11, cancellationToken);

        var windows = await host.LinkWindows.CountAsync(window => window.LinkId == 11, cancellationToken);

        // Assert
        Assert.Equal(GraphChangeOutcome.Changed, fare.Outcome);
        Assert.Equal(GraphChangeOutcome.Changed, closure.Outcome);
        Assert.Equal(0.2m, cheapest.Path!.Cost);
        Assert.Equal(
            13L,
            Assert.Single(cheapest.Path.Path)
                .Edge.Key);

        var journey = Assert.IsType<GraphJourney<long, long, long>>(earliest.Journey);
        Assert.Equal(
            13L,
            Assert.Single(journey)
                .Edge.Key);

        Assert.Equal(s_epoch.AddSeconds(30), journey.ArrivalUtc);
        Assert.Equal("link-11", original.Label);
        Assert.Equal(0, windows);
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }
}
