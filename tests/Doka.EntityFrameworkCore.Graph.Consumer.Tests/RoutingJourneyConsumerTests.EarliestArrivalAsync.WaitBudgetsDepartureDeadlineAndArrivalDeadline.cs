namespace Doka.Graph.Consumer.Tests;

public sealed partial class RoutingJourneyConsumerTests
{
    /// <summary>
    /// Enforces independent inclusive wait and deadline limits without charging initial delay as a visit wait.
    /// </summary>
    [Theory]
    [MemberData(nameof(PublicMutationContractTests.Targets), MemberType = typeof(PublicMutationContractTests))]
    public async Task EarliestArrivalAsync_WaitBudgetsDepartureDeadlineAndArrivalDeadline_AreIndependent(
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
            RoutingConsumerSeed.Link(11, 1, 2, seconds: 0),
            RoutingConsumerSeed.Link(12, 2, 4, seconds: 0));

        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        await RoutingConsumerSeed
            .Writer(host)
            .Edge(12)
            .Availability
            .ReplaceAsync(
                RoutingConsumerSeed.Windows(epoch.AddSeconds(20), epoch.AddSeconds(30)),
                cancellationToken);

        var bounded = RoutingConsumerSeed
            .Journey(
                host,
                waiting: JourneyWaiting.Allow(TimeSpan.FromSeconds(20), TimeSpan.FromSeconds(20)))
            .DepartAt(epoch)
            .FirstDepartureNoLaterThan(epoch)
            .ArrivalNoLaterThan(epoch.AddSeconds(20));

        // Act
        var inclusive = await bounded.EarliestArrivalAsync(cancellationToken);
        var earlierArrival = await bounded
            .ArrivalNoLaterThan(
                epoch
                    .AddSeconds(20)
                    .AddTicks(-1))
            .ExistsAsync(cancellationToken);

        var perVisit = await RoutingConsumerSeed
            .Journey(
                host,
                waiting: JourneyWaiting.Allow(TimeSpan.FromSeconds(19), null))
            .DepartAt(epoch)
            .ExistsAsync(cancellationToken);

        var total = await RoutingConsumerSeed
            .Journey(
                host,
                waiting: JourneyWaiting.Allow(null, TimeSpan.FromSeconds(19)))
            .DepartAt(epoch)
            .ExistsAsync(cancellationToken);

        var forbidden = await RoutingConsumerSeed
            .Journey(host)
            .DepartAt(epoch)
            .ExistsAsync(cancellationToken);

        var initialDelay = await RoutingConsumerSeed
            .Journey(
                host,
                source: 2,
                waiting: JourneyWaiting.Allow(TimeSpan.Zero, TimeSpan.Zero))
            .DepartNoEarlierThan(epoch)
            .FirstDepartureNoLaterThan(epoch.AddSeconds(20))
            .ArrivalNoLaterThan(epoch.AddSeconds(20))
            .EarliestArrivalAsync(cancellationToken);

        var earlierDeparture = await RoutingConsumerSeed
            .Journey(host, source: 2)
            .DepartNoEarlierThan(epoch)
            .FirstDepartureNoLaterThan(
                epoch
                    .AddSeconds(20)
                    .AddTicks(-1))
            .ExistsAsync(cancellationToken);

        // Assert
        var inclusiveJourney = Assert.IsType<GraphJourney<long, long, long>>(inclusive.Journey);
        var initialDelayJourney = Assert.IsType<GraphJourney<long, long, long>>(initialDelay.Journey);
        Assert.Equal(epoch.AddSeconds(20), inclusiveJourney.ArrivalUtc);
        Assert.Equal(TimeSpan.FromSeconds(20), inclusiveJourney.TotalWaiting);
        Assert.False(earlierArrival);
        Assert.False(perVisit);
        Assert.False(total);
        Assert.False(forbidden);
        Assert.Equal(TimeSpan.FromSeconds(20), initialDelayJourney.InitialDelay);
        Assert.Equal(TimeSpan.Zero, initialDelayJourney.TotalWaiting);
        Assert.False(earlierDeparture);
    }

    /// <summary>Respects mapped transfer and maximum-stay rules under the same controlled Host save.</summary>
    [Theory]
    [MemberData(nameof(PublicMutationContractTests.Targets), MemberType = typeof(PublicMutationContractTests))]
    public async Task EarliestArrivalAsync_Node_TransferAndMaximumStayBoundEachActualVisit(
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
            RoutingConsumerSeed.Link(11, 1, 2, seconds: 10),
            RoutingConsumerSeed.Link(12, 2, 4, seconds: 10));

        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var stop = await host.Stops.SingleAsync(row => row.Id == 2, cancellationToken);
        stop.MinimumTransfer = TimeSpan.FromSeconds(10);
        stop.MaximumWait = TimeSpan.FromSeconds(10);
        await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, cancellationToken);
        var query = RoutingConsumerSeed
            .Journey(host, waiting: JourneyWaiting.Allow(null, null))
            .DepartAt(epoch);

        // Act
        var accepted = await query.EarliestArrivalAsync(cancellationToken);
        stop.MaximumWait = TimeSpan.FromSeconds(9);
        await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, cancellationToken);
        var rejected = await query.ExistsAsync(cancellationToken);

        // Assert
        var acceptedJourney = Assert.IsType<GraphJourney<long, long, long>>(accepted.Journey);
        Assert.Equal(epoch.AddSeconds(30), acceptedJourney.ArrivalUtc);
        Assert.Equal(TimeSpan.FromSeconds(10), acceptedJourney.TotalWaiting);
        Assert.False(rejected);
    }

    /// <summary>Finds interior affine departures without discretizing candidates to stored microseconds.</summary>
    [Theory]
    [MemberData(nameof(PublicMutationContractTests.Targets), MemberType = typeof(PublicMutationContractTests))]
    public async Task EarliestArrivalAsync_AffineInteriorDepartureAndExactDeadline_MatchLiteralOracle(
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
            RoutingConsumerSeed.Link(11, 1, 2, seconds: 0),
            RoutingConsumerSeed.Link(12, 2, 4, seconds: 0));

        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var writer = RoutingConsumerSeed.Writer(host);
        await writer
            .Edge(11)
            .Availability
            .ReplaceAsync(
                RoutingConsumerSeed.Windows(epoch, epoch.AddSeconds(30)),
                cancellationToken);

        await writer
            .Edge(12)
            .Availability
            .ReplaceAsync(
                RoutingConsumerSeed.Windows(epoch.AddSeconds(30), epoch.AddSeconds(40)),
                cancellationToken);

        await writer
            .Edge(11)
            .WithDurations(RoutingGraph.Profile)
            .ReplaceProfileAsync(
                GraphDurationProfile.Create(
                [
                    new GraphDurationSection.Affine(
                        new GraphTimeWindow(epoch, epoch.AddSeconds(30)),
                        TimeSpan.FromSeconds(10),
                        epoch,
                        1,
                        1),
                ]),
                cancellationToken);

        await writer
            .Edge(12)
            .WithDurations(RoutingGraph.Profile)
            .ReplaceProfileAsync(
                GraphDurationProfile.Create(
                [
                    new GraphDurationSection.Constant(
                        new GraphTimeWindow(epoch.AddSeconds(30), epoch.AddSeconds(40)),
                        TimeSpan.Zero),
                ]),
                cancellationToken);

        var query = RoutingConsumerSeed
            .Journey(host, durations: RoutingGraph.Profile)
            .DepartNoEarlierThan(epoch)
            .FirstDepartureNoLaterThan(epoch.AddSeconds(10))
            .ArrivalNoLaterThan(epoch.AddSeconds(30));

        // Act
        var result = await query.EarliestArrivalAsync(cancellationToken);
        var excluded = await query
            .FirstDepartureNoLaterThan(
                epoch
                    .AddSeconds(10)
                    .AddTicks(-1))
            .ExistsAsync(cancellationToken);

        // Assert
        var resultJourney = Assert.IsType<GraphJourney<long, long, long>>(result.Journey);
        Assert.Equal(new long[] { 11, 12 }, resultJourney.Select(step => step.Edge.Key));
        Assert.Equal(epoch.AddSeconds(10), resultJourney.FirstDepartureUtc);
        Assert.Equal(epoch.AddSeconds(30), resultJourney.ArrivalUtc);
        Assert.Equal(TimeSpan.Zero, resultJourney.TotalWaiting);
        Assert.False(excluded);
    }

    /// <summary>Allows declared nonFIFO profiles and minimizes over delayed first departures.</summary>
    [Theory]
    [MemberData(nameof(PublicMutationContractTests.Targets), MemberType = typeof(PublicMutationContractTests))]
    public async Task EarliestArrivalAsync_NonFifoProfile_ChangesTheBestDepartureWithoutChangingExactDeparture(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var epoch = RoutingConsumerSeed.Epoch;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeScim: false);
        await using var host = RoutingConsumerSeed.Context(database);
        await RoutingConsumerSeed.SeedAsync(host, cancellationToken, RoutingConsumerSeed.Link(11, 1, 4));
        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var edge = RoutingConsumerSeed
            .Writer(host)
            .Edge(11);

        await edge.Availability.ReplaceAsync(
            RoutingConsumerSeed.Windows(epoch, epoch.AddSeconds(20)),
            cancellationToken);

        await edge
            .WithDurations(RoutingGraph.Profile)
            .ReplaceProfileAsync(
                GraphDurationProfile.Create(
                [
                    new GraphDurationSection.Constant(
                        new GraphTimeWindow(epoch, epoch.AddSeconds(10)),
                        TimeSpan.FromSeconds(100)),
                    new GraphDurationSection.Constant(
                        new GraphTimeWindow(epoch.AddSeconds(10), epoch.AddSeconds(20)),
                        TimeSpan.Zero),
                ]),
                cancellationToken);

        var query = RoutingConsumerSeed
            .Journey(host, durations: RoutingGraph.Profile)
            .DepartNoEarlierThan(epoch)
            .FirstDepartureNoLaterThan(epoch.AddSeconds(20));

        // Act
        var earliest = await query.EarliestArrivalAsync(cancellationToken);
        var exact = await query
            .DepartAt(epoch)
            .EarliestArrivalAsync(cancellationToken);

        var fastest = await query.FastestAsync(cancellationToken);

        // Assert
        var earliestJourney = Assert.IsType<GraphJourney<long, long, long>>(earliest.Journey);
        var exactJourney = Assert.IsType<GraphJourney<long, long, long>>(exact.Journey);
        var fastestJourney = Assert.IsType<GraphJourney<long, long, long>>(fastest.Journey);
        Assert.Equal(epoch.AddSeconds(10), earliestJourney.FirstDepartureUtc);
        Assert.Equal(epoch.AddSeconds(10), earliestJourney.ArrivalUtc);
        Assert.Equal(epoch.AddSeconds(100), exactJourney.ArrivalUtc);
        Assert.Equal(TimeSpan.Zero, fastestJourney.Duration);
    }

    /// <summary>
    /// Retains source revisits as intermediate visits and supports the already-at-target zero journey.
    /// </summary>
    [Theory]
    [MemberData(nameof(PublicMutationContractTests.Targets), MemberType = typeof(PublicMutationContractTests))]
    public async Task EarliestArrivalAsync_RevisitAndZeroEdgeJourneys_KeepActualOriginalsAndTimeThenHops(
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
            RoutingConsumerSeed.Link(11, 1, 2, seconds: 10),
            RoutingConsumerSeed.Link(12, 2, 1, seconds: 10),
            RoutingConsumerSeed.Link(13, 1, 4, seconds: 0),
            RoutingConsumerSeed.Link(14, 2, 2, seconds: 0));

        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        await RoutingConsumerSeed
            .Writer(host)
            .Edge(13)
            .Availability
            .ReplaceAsync(
                RoutingConsumerSeed.Windows(epoch.AddSeconds(20), epoch.AddSeconds(30)),
                cancellationToken);

        var query = RoutingConsumerSeed
            .Journey(host)
            .DepartAt(epoch)
            .ArrivalNoLaterThan(epoch.AddSeconds(20));

        // Act
        var revisit = await query.EarliestArrivalAsync(cancellationToken);
        var zero = await RoutingConsumerSeed
            .Journey(host, target: 1)
            .DepartAt(epoch)
            .FirstDepartureNoLaterThan(epoch.AddSeconds(-10))
            .FindAsync(cancellationToken);

        var delayed = await query
            .DepartNoEarlierThan(epoch)
            .EarliestArrivalAsync(cancellationToken);

        // Assert
        var revisitJourney = Assert.IsType<GraphJourney<long, long, long>>(revisit.Journey);
        var zeroJourney = Assert.IsType<GraphJourney<long, long, long>>(zero.Journey);
        var delayedJourney = Assert.IsType<GraphJourney<long, long, long>>(delayed.Journey);
        Assert.Equal(new long[] { 11, 12, 13 }, revisitJourney.Select(step => step.Edge.Key));
        Assert.Equal(epoch.AddSeconds(20), revisitJourney.ArrivalUtc);
        Assert.Equal(TimeSpan.Zero, revisitJourney.TotalWaiting);
        Assert.Empty(zeroJourney);
        Assert.Null(zeroJourney.FirstDepartureUtc);
        Assert.Equal(epoch, zeroJourney.ArrivalUtc);
        Assert.Equal(TimeSpan.Zero, zeroJourney.Duration);
        Assert.Equal(
            13L,
            Assert.Single(delayedJourney)
                .Edge.Key);

        Assert.Equal(epoch.AddSeconds(20), delayedJourney.ArrivalUtc);
    }
}
