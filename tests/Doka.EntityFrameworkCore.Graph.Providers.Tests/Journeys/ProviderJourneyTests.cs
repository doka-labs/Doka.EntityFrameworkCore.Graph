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

    /// <summary>Exercises the profile projection boundary separately from the ordinary one-row case.</summary>
    public static TheoryData<string, int> ProfileSizes
    {
        get
        {
            var cases = new TheoryData<string, int>();

            foreach (var target in ProviderTarget.Selected())
            {
                cases.Add(target.Alias, 0);
                cases.Add(target.Alias, 1);

                foreach (var sections in new[] { 128, 129, 1024 })
                {
                    cases.Add(new TheoryDataRow<string, int>(target.Alias, sections) { Explicit = true });
                }
            }

            return cases;
        }
    }

    /// <summary>Reuses the complete profile page when a later arrival must revisit the same link.</summary>
    [Theory]
    [MemberData(nameof(ProfileSizes))]
    public async Task EarliestArrivalAsync_ForcedRevisits_ReadEachDurationPageOnce(
        string target,
        int sections
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var epoch = ProviderSeed.Epoch;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        var commands = new ProviderStructuralComparisonTests.CandidateCommands();
        await using var host = database.CreateContext<ProviderContext>(options => new ProviderContext(
            new DbContextOptionsBuilder<ProviderContext>(options).AddInterceptors(commands)
                .Options));

        await ProviderSeed.InitializeAsync(
            host,
            cancellationToken,
            ProviderSeed.Edge(11, 1, 2),
            ProviderSeed.Edge(12, 2, 2),
            ProviderSeed.Edge(13, 2, 4));

        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        await ProviderSeed
            .Writer(host)
            .Edge(13)
            .Availability
            .ReplaceAsync(ProviderSeed.Windows(epoch.AddSeconds(3), null), cancellationToken);

        if (sections > 1)
        {
            // WHY: Adjacent equal durations would collapse during canonicalization. Keep the requested
            // profile size while traversing only its one-second opening segment.
            var profile = new GraphDurationSection[sections];

            for (var index = 0; index < profile.Length; index++)
            {
                profile[index] = new GraphDurationSection.Constant(
                    new GraphTimeWindow(
                        index == 0
                            ? null
                            : epoch.AddDays(index),
                        index == profile.Length - 1
                            ? null
                            : epoch.AddDays(index + 1)),
                    TimeSpan.FromSeconds(index + 1));
            }

            await ProviderSeed
                .Writer(host)
                .Edge(12)
                .WithDurations(ProviderGraph.Profile)
                .ReplaceProfileAsync(GraphDurationProfile.Create(profile), cancellationToken);
        }

        var query = ProviderSeed
            .Journey(
                host,
                durations: sections == 0
                    ? ProviderGraph.Fixed
                    : ProviderGraph.Profile)
            .DepartAt(epoch)
            .ArrivalNoLaterThan(epoch.AddSeconds(4));

        commands.Enabled = true;

        // Act
        var result = await query.EarliestArrivalAsync(cancellationToken);
        var reads = commands.Drain();

        // Assert
        var journey = Assert.IsType<GraphJourney<long, long, long>>(result.Journey);
        Assert.Equal(new long[] { 11, 12, 12, 13 }, journey.Select(step => step.Edge.Key));
        Assert.Equal(epoch.AddSeconds(4), journey.ArrivalUtc);

        // WHY: One projection per expanded owner page (1 and 2). The later two visits to 2 still charge
        // their transitions and evaluate availability at different instants, but need no fresh profile rows.
        Assert.Equal(
            sections == 0
                ? 0
                : 1 + (sections + 128) / 128,
            reads.Count(command => command.Sql.Contains("ProviderDurationSections", StringComparison.Ordinal)
                && command.Sql.Contains("BaseDuration", StringComparison.Ordinal)));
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
            .ReplaceAsync(ProviderSeed.Windows(epoch.AddSeconds(5), epoch.AddSeconds(100)), cancellationToken);

        await writer
            .Edge(13)
            .Availability
            .ReplaceAsync(ProviderSeed.Windows(epoch.AddSeconds(10), epoch.AddSeconds(100)), cancellationToken);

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
        AssertCompleteExplorations(exploredExists, exploredFind, exploredEarliest, exploredFastest, epoch);
        Assert.Equal(new long[] { 11, 12 }, exactDepartureWitness.Select(step => step.Edge.Key));
        Assert.Empty(host.ChangeTracker.Entries());
    }

    private static void AssertCompleteExplorations(
        GraphJourneyExploration<long, long, long> exploredExists,
        GraphJourneyExploration<long, long, long> exploredFind,
        GraphJourneyExploration<long, long, long> exploredEarliest,
        GraphJourneyExploration<long, long, long> exploredFastest,
        DateTime epoch
    )
    {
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
            .ReplaceAsync(ProviderSeed.Windows(epoch.AddSeconds(20), epoch.AddSeconds(30)), cancellationToken);

        var bounded = ProviderSeed
            .Journey(host, JourneyWaiting.Allow(TimeSpan.FromSeconds(20), TimeSpan.FromSeconds(20)))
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
            .JourneysBetween(1, 1, ProviderGraph.Fixed, GraphEdgeAvailabilityRule.AtDeparture, JourneyWaiting.Forbidden)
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
            .ReplaceAsync(ProviderSeed.Windows(epoch.AddSeconds(30), epoch.AddSeconds(40)), cancellationToken);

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
