namespace Doka.Graph.Providers.Tests;

public sealed partial class ProviderConsumerTests
{
    /// <summary>The routing service executes exact fares and timed profiles through the native adapter.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task CheapestAsync_RoutingService_ProvesCheapestAndEarliestPublicResults(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var host = database.CreateContext<RoutingGraphContext>(options => new RoutingGraphContext(options));
        await SeedRoutingAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            database.Target.ReadIsolation,
            cancellationToken);

        var service = new RoutingService(host);

        // Act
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

        // Assert
        Assert.Equal(0.3m, cheapest.Path!.Cost);
        Assert.Equal(new long[] { 11, 12 }, cheapest.Path.Path.Select(step => step.Edge.Key));
        var journey = Assert.IsType<GraphJourney<long, long, long>>(earliest.Journey);
        Assert.Equal(new long[] { 11, 12 }, journey.Select(step => step.Edge.Key));
        Assert.Equal(s_epoch, journey.FirstDepartureUtc);
        Assert.Equal(s_epoch.AddSeconds(20), journey.ArrivalUtc);
        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }
}
