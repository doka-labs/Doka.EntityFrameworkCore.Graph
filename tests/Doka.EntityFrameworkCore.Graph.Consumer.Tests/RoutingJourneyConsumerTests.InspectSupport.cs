namespace Doka.Graph.Consumer.Tests;

public sealed partial class RoutingJourneyConsumerTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>
    /// Exercises all exact and exploratory objectives while separating fastest travel from earliest arrival.
    /// </summary>
    [Theory]
    [MemberData(nameof(PublicMutationContractTests.Targets), MemberType = typeof(PublicMutationContractTests))]
    public async Task InspectSupport_EveryObjective_UsesActualDepartureAndKeepsItsOwnedWitness(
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
            RoutingConsumerSeed.Link(11, 1, 2, seconds: 2),
            RoutingConsumerSeed.Link(12, 2, 4, seconds: 2),
            RoutingConsumerSeed.Link(13, 1, 4, seconds: 1));

        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var writer = RoutingConsumerSeed.Writer(host);
        await writer
            .Edge(12)
            .Availability
            .ReplaceAsync(RoutingConsumerSeed.Windows(epoch.AddSeconds(5), epoch.AddSeconds(100)), cancellationToken);

        await writer
            .Edge(13)
            .Availability
            .ReplaceAsync(RoutingConsumerSeed.Windows(epoch.AddSeconds(10), epoch.AddSeconds(100)), cancellationToken);

        var query = RoutingConsumerSeed
            .Journey(host, waiting: JourneyWaiting.Allow(null, null))
            .DepartNoEarlierThan(epoch)
            .FirstDepartureNoLaterThan(epoch.AddSeconds(10))
            .ArrivalNoLaterThan(epoch.AddSeconds(11));

        // Act
        var support = query.InspectSupport(GraphJourneyObjective.EarliestArrival);
        var exists = await query.ExistsAsync(cancellationToken);
        var any = await query.FindAsync(cancellationToken);
        var earliest = await query.EarliestArrivalAsync(cancellationToken);
        var viaService = await new RoutingService(host).EarliestAsync(
            1,
            4,
            epoch,
            epoch.AddSeconds(10),
            epoch.AddSeconds(11),
            null,
            null,
            cancellationToken);

        var fastest = await query.FastestAsync(cancellationToken);
        var existenceExploration = await query.ExploreExistsAsync(cancellationToken);
        var anyExploration = await query.ExploreFindAsync(cancellationToken);
        var earliestExploration = await query.ExploreEarliestArrivalAsync(cancellationToken);
        var fastestExploration = await query.ExploreFastestAsync(cancellationToken);
        var exactDeparture = await query
            .DepartAt(epoch)
            .FastestAsync(cancellationToken);

        // Assert
        var existenceExplorationResult =
            Assert.IsType<GraphJourneyResult<long, long, long>>(existenceExploration.Result);

        var anyExplorationResult = Assert.IsType<GraphJourneyResult<long, long, long>>(anyExploration.Result);
        var earliestExplorationResult = Assert.IsType<GraphJourneyResult<long, long, long>>(earliestExploration.Result);
        var fastestExplorationResult = Assert.IsType<GraphJourneyResult<long, long, long>>(fastestExploration.Result);
        var earliestJourney = Assert.IsType<GraphJourney<long, long, long>>(earliest.Journey);
        var viaServiceJourney = Assert.IsType<GraphJourney<long, long, long>>(viaService.Journey);
        var fastestJourney = Assert.IsType<GraphJourney<long, long, long>>(fastest.Journey);
        var exploredEarliestJourney = Assert.IsType<GraphJourney<long, long, long>>(earliestExplorationResult.Journey);
        var exploredFastestJourney = Assert.IsType<GraphJourney<long, long, long>>(fastestExplorationResult.Journey);
        var exactDepartureJourney = Assert.IsType<GraphJourney<long, long, long>>(exactDeparture.Journey);
        Assert.NotEqual(GraphSupportStatus.Unsupported, support.Status);
        Assert.True(exists);
        Assert.True(any.Exists);
        Assert.False(any.IsOptimal);
        Assert.True(earliest.IsOptimal);
        Assert.Equal(new long[] { 11, 12 }, earliestJourney.Select(step => step.Edge.Key));
        Assert.Equal(epoch.AddSeconds(7), earliestJourney.ArrivalUtc);
        Assert.Equal(epoch.AddSeconds(7), viaServiceJourney.ArrivalUtc);
        Assert.Equal(TimeSpan.FromSeconds(3), earliestJourney.TotalWaiting);
        Assert.Equal(
            13L,
            Assert.Single(fastestJourney)
                .Edge.Key);

        Assert.Equal(epoch.AddSeconds(10), fastestJourney.FirstDepartureUtc);
        Assert.Equal(epoch.AddSeconds(11), fastestJourney.ArrivalUtc);
        Assert.Equal(TimeSpan.FromSeconds(1), fastestJourney.Duration);
        Assert.Equal(TimeSpan.FromSeconds(10), fastestJourney.InitialDelay);
        Assert.Equal(TimeSpan.Zero, fastestJourney.TotalWaiting);
        Assert.True(existenceExploration.IsComplete);
        Assert.True(existenceExplorationResult.Exists);
        Assert.True(anyExploration.IsComplete);
        Assert.True(anyExplorationResult.Exists);
        Assert.Equal(epoch.AddSeconds(7), exploredEarliestJourney.ArrivalUtc);
        Assert.Equal(TimeSpan.FromSeconds(1), exploredFastestJourney.Duration);
        Assert.Equal(new long[] { 11, 12 }, exactDepartureJourney.Select(step => step.Edge.Key));
        Assert.Equal(epoch.AddSeconds(7), exactDepartureJourney.ArrivalUtc);
        Assert.Equal(new long[] { 11, 12 }, earliestJourney.Select(step => step.Edge.Key));
        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }
}
