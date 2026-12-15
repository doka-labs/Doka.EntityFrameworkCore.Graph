namespace Doka.Graph.Consumer.Tests;

/// <summary>Qualifies the separate single-presence and required-FIFO representations through public mappings.</summary>
public sealed class RoutingSingleIntervalConsumerTests
{
    private readonly ConsumerDatabaseFixture _fixture;

    public RoutingSingleIntervalConsumerTests(
        ConsumerDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Compares a stored half-open interval at tick boundaries without an admission table.</summary>
    [Theory]
    [MemberData(nameof(PublicMutationContractTests.Targets), MemberType = typeof(PublicMutationContractTests))]
    public async Task LongCountAsync_SingleInterval_UsesNativeBoundsAndKeepsSubmicrosecondRequests(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var start = RoutingConsumerSeed.Epoch;
        var end = start.AddMicroseconds(1);
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeScim: false);
        var probe = new IntervalProbe();
        await using var host = database.CreateContext<SingleRoutingContext>(options => new SingleRoutingContext(
            new DbContextOptionsBuilder<SingleRoutingContext>(options).AddInterceptors(probe)
                .Options));

        await SeedAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var scope = host
            .Graph<SingleRoutingGraph>()
            .InGraph(1L)
            .Structural();

        await scope
            .Mutations()
            .Edge(11)
            .Availability
            .ReplaceAsync(RoutingConsumerSeed.Windows(start, end), cancellationToken);

        probe.Enabled = true;

        // Act
        var before = await scope
            .AsOf(start.AddTicks(-1))
            .Edges
            .LongCountAsync(cancellationToken);

        var first = await scope
            .AsOf(start)
            .Edges
            .LongCountAsync(cancellationToken);

        var last = await scope
            .AsOf(end.AddTicks(-1))
            .Edges
            .LongCountAsync(cancellationToken);

        var after = await scope
            .AsOf(end)
            .Edges
            .LongCountAsync(cancellationToken);

        // Assert
        Assert.Equal(0L, before);
        Assert.Equal(1L, first);
        Assert.Equal(1L, last);
        Assert.Equal(0L, after);
        Assert.True(probe.NativeBounds);
    }

    /// <summary>Preserves the original error for a present reversed window outside the requested instant.</summary>
    [Theory]
    [MemberData(nameof(PublicMutationContractTests.Targets), MemberType = typeof(PublicMutationContractTests))]
    public async Task LongCountAsync_ReversedStoredBounds_ReportsTheOriginalWindowFailure(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var start = RoutingConsumerSeed.Epoch;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeScim: false);
        await using var host =
            database.CreateContext<SingleRoutingContext>(options => new SingleRoutingContext(options));

        await SeedAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        // WHY: Simulate an out-of-band write that bypassed the graph mutation validator.
        await host.Links.ExecuteUpdateAsync(
            update => update
                .SetProperty(row => row.StartUtc, start)
                .SetProperty(row => row.EndUtc, start.AddDays(-1)),
            cancellationToken);

        var edges = host
            .Graph<SingleRoutingGraph>()
            .InGraph(1L)
            .Structural()
            .AsOf(start.AddDays(1))
            .Edges;

        // Act
        var failure = await Record.ExceptionAsync(async () => await edges.LongCountAsync(cancellationToken));

        // Assert
        Assert.Equal(
            GraphTimeFailureReason.ReversedWindow,
            Assert.IsType<GraphTimeException>(failure)
                .Reason);
    }

    /// <summary>
    /// Rejects a disconnected single-interval result distinctly and represents empty availability by presence.
    /// </summary>
    [Theory]
    [MemberData(nameof(PublicMutationContractTests.Targets), MemberType = typeof(PublicMutationContractTests))]
    public async Task WithdrawAsync_SinglePresence_DistinguishesEmptyUnboundedAndUnrepresentableSplit(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var epoch = RoutingConsumerSeed.Epoch;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeScim: false);
        await using var host =
            database.CreateContext<SingleRoutingContext>(options => new SingleRoutingContext(options));

        await SeedAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var scope = host
            .Graph<SingleRoutingGraph>()
            .InGraph(1L)
            .Structural();

        var edge = scope
            .Mutations()
            .Edge(11);

        await edge.Availability.ReplaceAsync(RoutingConsumerSeed.Windows(epoch, epoch.AddHours(3)), cancellationToken);
        var before = await edge.ReadVersionAsync(cancellationToken);

        // Act
        var split = await Record.ExceptionAsync(() => edge.Availability.WithdrawAsync(
            RoutingConsumerSeed.Windows(epoch.AddHours(1), epoch.AddHours(2)),
            cancellationToken));

        var same = await edge.ReadVersionAsync(cancellationToken);
        var intact = await host
            .Links
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        await edge.Availability.ReplaceAsync(GraphWindowSet.Empty, cancellationToken);
        var empty = await host
            .Links
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        var temporalCount = await scope
            .AsOf(epoch)
            .Edges
            .LongCountAsync(cancellationToken);

        await edge.Availability.ReplaceAsync(GraphWindowSet.Unbounded, cancellationToken);
        var unbounded = await host
            .Links
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        var available = await scope
            .AsOf(epoch.AddYears(20))
            .Edges
            .LongCountAsync(cancellationToken);

        // Assert
        Assert.Equal(
            GraphMutationRejectionReason.UnrepresentableTemporalResult,
            Assert.IsType<GraphMutationRejectedException>(split)
                .Reason);

        Assert.Equal(before.Export(), same.Export());
        Assert.True(intact.Present);
        Assert.Equal(epoch, intact.StartUtc);
        Assert.Equal(epoch.AddHours(3), intact.EndUtc);
        Assert.False(empty.Present);
        Assert.Equal(11L, empty.Id);
        Assert.Equal("Host link", empty.Label);
        Assert.Equal(0L, temporalCount);
        Assert.True(unbounded.Present);
        Assert.Null(unbounded.StartUtc);
        Assert.Null(unbounded.EndUtc);
        Assert.Equal(1L, available);
    }

    /// <summary>
    /// Rejects nonFIFO and incomplete profiles atomically before owner versions or persisted sections change.
    /// </summary>
    [Theory]
    [MemberData(nameof(PublicMutationContractTests.Targets), MemberType = typeof(PublicMutationContractTests))]
    public async Task ReplaceProfileAsync_RequiredFifoAndCoverage_AreValidatedAtTheActualMutationBoundary(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var epoch = RoutingConsumerSeed.Epoch;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeScim: false);
        await using var host =
            database.CreateContext<SingleRoutingContext>(options => new SingleRoutingContext(options));

        await SeedAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var edge = host
            .Graph<SingleRoutingGraph>()
            .InGraph(1L)
            .Structural()
            .Mutations()
            .Edge(11);

        var before = await edge.ReadVersionAsync(cancellationToken);
        var nonFifo = GraphDurationProfile.Create(
        [
            new GraphDurationSection.Constant(new GraphTimeWindow(null, epoch), TimeSpan.FromSeconds(100)),
            new GraphDurationSection.Constant(new GraphTimeWindow(epoch, null), TimeSpan.Zero),
        ]);

        var gap = GraphDurationProfile.Create(
            [new GraphDurationSection.Constant(new GraphTimeWindow(epoch, epoch.AddHours(1)), TimeSpan.Zero)]);

        // Act
        var fifoFailure = await Record.ExceptionAsync(() => edge
            .WithDurations(SingleRoutingGraph.Profile)
            .ReplaceProfileAsync(nonFifo, cancellationToken));

        var coverageFailure = await Record.ExceptionAsync(() => edge
            .WithDurations(SingleRoutingGraph.Profile)
            .ReplaceProfileAsync(gap, cancellationToken));

        var after = await edge.ReadVersionAsync(cancellationToken);
        var section = await host
            .Sections
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        var result = await host
            .Graph<SingleRoutingGraph>()
            .InGraph(1L)
            .JourneysBetween(
                1,
                4,
                SingleRoutingGraph.Profile,
                GraphEdgeAvailabilityRule.AtDeparture,
                JourneyWaiting.Forbidden)
            .DepartAt(epoch)
            .EarliestArrivalAsync(cancellationToken);

        // Assert
        Assert.False(nonFifo.IsFifo);
        Assert.Equal(
            GraphDurationFailureReason.NonFifo,
            Assert.IsType<GraphDurationException>(fifoFailure)
                .DurationReason);

        if (coverageFailure is not GraphMutationRejectedException)
        {
            Assert.Fail("Expected duration coverage rejection. Observed: " + coverageFailure);
        }

        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(coverageFailure)
                .Reason);

        Assert.Equal(before.Export(), after.Export());
        Assert.Equal(TimeSpan.FromSeconds(1), section.BaseDuration);
        Assert.Null(section.StartUtc);
        Assert.Null(section.EndUtc);
        Assert.Equal(epoch.AddSeconds(1), result.Journey!.ArrivalUtc);
    }

    private static async Task SeedAsync(
        SingleRoutingContext host,
        CancellationToken cancellationToken
    )
    {
        await host.Database.EnsureCreatedAsync(cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var scope = host
            .Graph<SingleRoutingGraph>()
            .InGraph(1L)
            .Structural();

        await scope
            .Maintenance()
            .RebuildAsync(cancellationToken);

        host.Stops.AddRange(new SingleRoutingStop { Id = 1 }, new SingleRoutingStop { Id = 4 });
        host.Links.Add(
            new SingleRoutingLink
            {
                Id = 11,
                Source = 1,
                Target = 4,
                Present = true,
                Label = "Host link",
            });

        host.Sections.Add(
            new RoutingDurationSection
            {
                LinkId = 11,
                Kind = GraphDurationSectionKind.Constant,
                BaseDuration = TimeSpan.FromSeconds(1),
                OriginUtc = RoutingConsumerSeed.Epoch,
                ElapsedTicks = 1,
            });

        await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, cancellationToken);
        await scope
            .Maintenance()
            .InitializePrivateProofsAsync(cancellationToken);

        await transaction.CommitAsync(cancellationToken);
        host.ChangeTracker.Clear();
    }

    private sealed class IntervalProbe : DbCommandInterceptor
    {
        internal bool Enabled { get; set; }
        internal bool NativeBounds { get; private set; }

        /// <inheritdoc />
        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default
        )
        {
            if (Enabled
                && command.CommandText.Contains("SingleLinks", StringComparison.Ordinal)
                && command.CommandText.Contains("StartUtc` <=", StringComparison.Ordinal)
                && command.CommandText.Contains("EndUtc` >", StringComparison.Ordinal))
            {
                NativeBounds = true;
            }

            return ValueTask.FromResult(result);
        }
    }
}
