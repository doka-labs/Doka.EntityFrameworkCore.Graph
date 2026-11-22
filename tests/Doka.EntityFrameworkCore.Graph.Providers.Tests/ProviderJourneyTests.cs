namespace Doka.Graph.Providers.Tests;

/// <summary>
/// Checks actual departures, waiting, duration profiles and optimal timed witnesses across providers.
/// </summary>
public sealed class ProviderJourneyTests
{
    private readonly ProviderDatabaseFixture _fixture;

    public ProviderJourneyTests(
        ProviderDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Distinguishes earliest arrival from fastest travel without charging initial delay as waiting.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task InspectSupport_EveryJourneyObjective_PreservesActualDepartureAndOwnedWitness(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var epoch = ProviderSeed.Epoch;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await ProviderSeed.InitializeAsync(
            database,
            host,
            cancellationToken,
            ProviderSeed.Edge(11, 1, 2, seconds: 2),
            ProviderSeed.Edge(12, 2, 4, seconds: 2),
            ProviderSeed.Edge(13, 1, 4, seconds: 1));

        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        var writer = ProviderSeed.Writer(host);
        await writer
            .Edge(12)
            .Availability
            .ReplaceAsync(
                ProviderSeed.Windows(
                    epoch.AddSeconds(5),
                    epoch.AddSeconds(100)),
                cancellationToken);

        await writer
            .Edge(13)
            .Availability
            .ReplaceAsync(
                ProviderSeed.Windows(
                    epoch.AddSeconds(10),
                    epoch.AddSeconds(100)),
                cancellationToken);

        var query = ProviderSeed
            .Journey(host, JourneyWaiting.Allow(null, null))
            .DepartNoEarlierThan(epoch)
            .FirstDepartureNoLaterThan(epoch.AddSeconds(10))
            .ArrivalNoLaterThan(epoch.AddSeconds(11));

        // Act
        var support = query.InspectSupport(GraphJourneyObjective.EarliestArrival);
        var exists = await query.ExistsAsync(cancellationToken);
        var any = await query.FindAsync(cancellationToken);
        var earliest = await query.EarliestArrivalAsync(cancellationToken);
        var fastest = await query.FastestAsync(cancellationToken);
        var exploredExists = await query.ExploreExistsAsync(cancellationToken);
        var exploredFind = await query.ExploreFindAsync(cancellationToken);
        var exploredEarliest = await query.ExploreEarliestArrivalAsync(cancellationToken);
        var exploredFastest = await query.ExploreFastestAsync(cancellationToken);
        var exactDeparture = await query
            .DepartAt(epoch)
            .FastestAsync(cancellationToken);

        // Assert
        var earliestWitness = Assert.IsType<GraphJourney<long, long, long>>(earliest.Journey);
        var fastestWitness = Assert.IsType<GraphJourney<long, long, long>>(fastest.Journey);
        var exactDepartureWitness = Assert.IsType<GraphJourney<long, long, long>>(exactDeparture.Journey);
        Assert.NotEqual(GraphSupportStatus.Unsupported, support.Status);
        Assert.True(exists);
        Assert.True(any.Exists);
        Assert.False(any.IsOptimal);
        Assert.True(earliest.IsOptimal);
        Assert.Equal(new long[] { 11, 12 }, earliestWitness.Select(step => step.Edge.Key));
        Assert.Equal(epoch.AddSeconds(7), earliestWitness.ArrivalUtc);
        Assert.Equal(TimeSpan.FromSeconds(3), earliestWitness.TotalWaiting);
        Assert.Equal(
            13L,
            Assert.Single(fastestWitness)
                .Edge.Key);

        Assert.Equal(epoch.AddSeconds(10), fastestWitness.FirstDepartureUtc);
        Assert.Equal(epoch.AddSeconds(11), fastestWitness.ArrivalUtc);
        Assert.Equal(TimeSpan.FromSeconds(1), fastestWitness.Duration);
        Assert.Equal(TimeSpan.FromSeconds(10), fastestWitness.InitialDelay);
        Assert.Equal(TimeSpan.Zero, fastestWitness.TotalWaiting);
        Assert.True(exploredExists.IsComplete);
        Assert.True(
            Assert.IsType<GraphJourneyResult<long, long, long>>(exploredExists.Result)
                .Exists);

        Assert.True(exploredFind.IsComplete);
        Assert.True(
            Assert.IsType<GraphJourneyResult<long, long, long>>(exploredFind.Result)
                .Exists);

        Assert.True(exploredEarliest.IsComplete);
        Assert.True(exploredFastest.IsComplete);
        Assert.Equal(
            epoch.AddSeconds(7),
            Assert.IsType<GraphJourneyResult<long, long, long>>(exploredEarliest.Result)
                .Journey!.ArrivalUtc);

        Assert.Equal(
            TimeSpan.FromSeconds(1),
            Assert.IsType<GraphJourneyResult<long, long, long>>(exploredFastest.Result)
                .Journey!.Duration);

        Assert.Equal(new long[] { 11, 12 }, exactDepartureWitness.Select(step => step.Edge.Key));
        Assert.Empty(host.ChangeTracker.Entries());
    }

    /// <summary>Enforces independent optional waiting and inclusive deadlines, including zero-duration edges.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task ToListAsync_WaitBudgetsAndInclusiveDeadlines_RemainIndependent(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var epoch = ProviderSeed.Epoch;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await ProviderSeed.InitializeAsync(
            database,
            host,
            cancellationToken,
            ProviderSeed.Edge(11, 1, 2, seconds: 0),
            ProviderSeed.Edge(12, 2, 4, seconds: 0));

        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        await ProviderSeed
            .Writer(host)
            .Edge(12)
            .Availability
            .ReplaceAsync(
                ProviderSeed.Windows(
                    epoch.AddSeconds(20),
                    epoch.AddSeconds(30)),
                cancellationToken);

        var bounded = ProviderSeed
            .Journey(
                host,
                JourneyWaiting.Allow(TimeSpan.FromSeconds(20), TimeSpan.FromSeconds(20)))
            .DepartAt(epoch)
            .FirstDepartureNoLaterThan(epoch)
            .ArrivalNoLaterThan(epoch.AddSeconds(20));

        // Act
        var persistedDurations = await host
            .Edges
            .AsNoTracking()
            .OrderBy(edge => edge.Id)
            .Select(edge => edge.Duration)
            .ToListAsync(cancellationToken);

        var inclusive = await bounded.EarliestArrivalAsync(cancellationToken);
        var earlier = await bounded
            .ArrivalNoLaterThan(
                epoch
                    .AddSeconds(20)
                    .AddTicks(-1))
            .ExistsAsync(cancellationToken);

        var perVisit = await ProviderSeed
            .Journey(host, JourneyWaiting.Allow(TimeSpan.FromSeconds(19), null))
            .DepartAt(epoch)
            .ExistsAsync(cancellationToken);

        var total = await ProviderSeed
            .Journey(host, JourneyWaiting.Allow(null, TimeSpan.FromSeconds(19)))
            .DepartAt(epoch)
            .ExistsAsync(cancellationToken);

        var forbidden = await ProviderSeed
            .Journey(host)
            .DepartAt(epoch)
            .ExistsAsync(cancellationToken);

        var already = await ProviderSeed
            .Scope(host)
            .JourneysBetween(
                1,
                1,
                ProviderGraph.Fixed,
                GraphEdgeAvailabilityRule.AtDeparture,
                JourneyWaiting.Forbidden)
            .DepartAt(epoch)
            .EarliestArrivalAsync(cancellationToken);

        // Assert
        Assert.Equal(new[] { TimeSpan.Zero, TimeSpan.Zero }, persistedDurations);
        Assert.Equal(epoch.AddSeconds(20), inclusive.Journey!.ArrivalUtc);
        Assert.Equal(TimeSpan.FromSeconds(20), inclusive.Journey.TotalWaiting);
        Assert.False(earlier);
        Assert.False(perVisit);
        Assert.False(total);
        Assert.False(forbidden);
        Assert.True(already.Exists);
        Assert.Empty(already.Journey!);
        Assert.Equal(epoch, already.Journey!.ArrivalUtc);
        Assert.Equal(TimeSpan.Zero, already.Journey.Duration);
        Assert.Null(already.Journey.FirstDepartureUtc);
    }

    /// <summary>Preserves rational affine profile arithmetic at an interior optimal departure.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task EarliestArrivalAsync_AffineProfiles_FindInteriorDeparturesWithoutAStoragePrecisionGrid(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var epoch = ProviderSeed.Epoch;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await ProviderSeed.InitializeAsync(
            database,
            host,
            cancellationToken,
            ProviderSeed.Edge(11, 1, 2, seconds: 0),
            ProviderSeed.Edge(12, 2, 4, seconds: 0));

        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        var writer = ProviderSeed.Writer(host);
        await writer
            .Edge(11)
            .Availability
            .ReplaceAsync(ProviderSeed.Windows(epoch, epoch.AddSeconds(30)), cancellationToken);

        await writer
            .Edge(12)
            .Availability
            .ReplaceAsync(
                ProviderSeed.Windows(
                    epoch.AddSeconds(30),
                    epoch.AddSeconds(40)),
                cancellationToken);

        await writer
            .Edge(11)
            .WithDurations(ProviderGraph.Profile)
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
            .WithDurations(ProviderGraph.Profile)
            .ReplaceProfileAsync(
                GraphDurationProfile.Create(
                [
                    new GraphDurationSection.Constant(
                        new GraphTimeWindow(epoch.AddSeconds(30), epoch.AddSeconds(40)),
                        TimeSpan.Zero),
                ]),
                cancellationToken);

        var query = ProviderSeed
            .Journey(host, durations: ProviderGraph.Profile)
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
        var witness = Assert.IsType<GraphJourney<long, long, long>>(result.Journey);
        Assert.Equal(new long[] { 11, 12 }, witness.Select(step => step.Edge.Key));
        Assert.Equal(epoch.AddSeconds(10), witness.FirstDepartureUtc);
        Assert.Equal(epoch.AddSeconds(30), witness.ArrivalUtc);
        Assert.False(excluded);
        Assert.Empty(host.ChangeTracker.Entries());
    }
}
