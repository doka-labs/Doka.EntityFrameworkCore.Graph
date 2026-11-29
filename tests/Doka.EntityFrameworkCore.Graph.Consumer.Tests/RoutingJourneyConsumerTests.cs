namespace Doka.Graph.Consumer.Tests;

/// <summary>Checks timed public routing results against independently specified paths and UTC instants.</summary>
public sealed partial class RoutingJourneyConsumerTests
{
    private readonly ConsumerDatabaseFixture _fixture;

    public RoutingJourneyConsumerTests(
        ConsumerDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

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

        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var writer = RoutingConsumerSeed.Writer(host);
        await writer
            .Edge(12)
            .Availability
            .ReplaceAsync(
                RoutingConsumerSeed.Windows(epoch.AddSeconds(5), epoch.AddSeconds(100)),
                cancellationToken);

        await writer
            .Edge(13)
            .Availability
            .ReplaceAsync(
                RoutingConsumerSeed.Windows(epoch.AddSeconds(10), epoch.AddSeconds(100)),
                cancellationToken);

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

    /// <summary>
    /// Rejects incomplete duration replacement atomically and preserves no-op versions and cancellation identity.
    /// </summary>
    [Theory]
    [MemberData(nameof(PublicMutationContractTests.Targets), MemberType = typeof(PublicMutationContractTests))]
    public async Task ReplaceAsync_DurationCoverageFailureNoopAndCancellation_LeaveTheOwnerUsable(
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

        var version = await edge.ReadVersionAsync(cancellationToken);
        using var canceled = new CancellationTokenSource();
        await canceled.CancelAsync();

        // Act
        var noop = await edge
            .WithDurations(RoutingGraph.Fixed)
            .ReplaceAsync(TimeSpan.FromSeconds(1), cancellationToken);

        var same = await edge.ReadVersionAsync(cancellationToken);
        var failure = await Record.ExceptionAsync(() => edge
            .WithDurations(RoutingGraph.Profile)
            .ReplaceProfileAsync(
                GraphDurationProfile.Create(
                [
                    new GraphDurationSection.Constant(
                        new GraphTimeWindow(epoch, epoch.AddHours(1)),
                        TimeSpan.FromSeconds(2)),
                ]),
                cancellationToken));

        var cancellation = await Record.ExceptionAsync(() => edge.Availability
            .ReplaceAsync(GraphWindowSet.Empty, canceled.Token));

        var result = await RoutingConsumerSeed
            .Journey(host, durations: RoutingGraph.Profile)
            .DepartAt(epoch)
            .EarliestArrivalAsync(cancellationToken);

        var rows = await host
            .Sections
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        // Assert
        var resultJourney = Assert.IsType<GraphJourney<long, long, long>>(result.Journey);
        Assert.Equal(GraphChangeOutcome.Unchanged, noop.Outcome);
        Assert.Equal(version.Export(), same.Export());

        if (failure is not GraphMutationRejectedException)
        {
            Assert.Fail("Expected duration coverage rejection. Observed: " + failure);
        }

        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(failure)
                .Reason);

        Assert.Equal(
            canceled.Token,
            Assert.IsType<OperationCanceledException>(cancellation, exactMatch: false)
                .CancellationToken);

        Assert.Equal(epoch.AddSeconds(1), resultJourney.ArrivalUtc);
        Assert.Equal(
            TimeSpan.FromSeconds(1),
            Assert.Single(rows)
                .BaseDuration);

        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    /// <summary>
    /// Budget stops remain unknown, exact terminals fail and canceled calls preserve their original signal.
    /// </summary>
    [Theory]
    [MemberData(nameof(PublicMutationContractTests.Targets), MemberType = typeof(PublicMutationContractTests))]
    public async Task
        ExploreEarliestArrivalAsync_ExplorationBudget_CancelAndDisposedRentalPreservePublicFailureContracts(
            string target
        )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeScim: false);
        var host = RoutingConsumerSeed.Context(database);
        await RoutingConsumerSeed.SeedAsync(host, cancellationToken, RoutingConsumerSeed.Link(11, 1, 4));
        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var query = RoutingConsumerSeed
            .Scope(host)
            .WithQueryOptions(new GraphQueryOptions { MaxRetainedSearchStates = 0 })
            .JourneysBetween(
                1,
                4,
                RoutingGraph.Fixed,
                GraphEdgeAvailabilityRule.AtDeparture,
                JourneyWaiting.Forbidden)
            .DepartAt(RoutingConsumerSeed.Epoch);

        using var canceled = new CancellationTokenSource();
        await canceled.CancelAsync();

        // Act
        var explored = await query.ExploreEarliestArrivalAsync(cancellationToken);
        var exact = await Record.ExceptionAsync(() => query.EarliestArrivalAsync(cancellationToken));
        var cancellation = await Record.ExceptionAsync(() => query.ExistsAsync(canceled.Token));
        var recovered = await RoutingConsumerSeed
            .Journey(host)
            .DepartAt(RoutingConsumerSeed.Epoch)
            .ExistsAsync(cancellationToken);

        await host.DisposeAsync();
        var disposed = Record.Exception(() => query.InspectSupport(GraphJourneyObjective.Any));

        // Assert

        Assert.False(explored.IsComplete);
        Assert.Null(explored.Result);
        Assert.Equal(GraphStopReason.RetainedStateLimit, explored.StopReason);
        Assert.IsType<GraphBudgetExceededException>(exact);
        Assert.Equal(
            canceled.Token,
            Assert.IsType<OperationCanceledException>(cancellation, exactMatch: false)
                .CancellationToken);

        Assert.True(recovered);
        Assert.Equal(
            GraphErrorCode.LifetimeExpired,
            Assert.IsType<GraphException>(disposed)
                .Code);
    }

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
