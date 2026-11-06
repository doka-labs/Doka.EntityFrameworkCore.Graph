namespace Doka.Graph.Consumer.Tests;

/// <summary>Consumes persisted temporal views and atomic owner changes through public contracts.</summary>
public sealed class RoutingTemporalConsumerTests
{
    private readonly ConsumerDatabaseFixture _fixture;

    public RoutingTemporalConsumerTests(
        ConsumerDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>
    /// Retains request ticks, floors stored windows, converts input once and resets Structural explicitly.
    /// </summary>
    [Theory]
    [MemberData(nameof(PublicMutationContractTests.Targets), MemberType = typeof(PublicMutationContractTests))]
    public async Task AsOfHalfOpenBoundariesAndUtcInputAreDistinctFromStructural(
        string target
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        var epoch = RoutingConsumerSeed.Epoch;
        await using var database = await _fixture.CreateAsync(target, token, initializeScim: false);
        await using var host = RoutingConsumerSeed.Context(database);
        await RoutingConsumerSeed.SeedAsync(host, token, RoutingConsumerSeed.Link(11, 1, 4));
        await using var transaction = await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, token);
        await RoutingConsumerSeed
            .Writer(host)
            .Edge(11)
            .Availability
            .ReplaceAsync(
                RoutingConsumerSeed.Windows(epoch.AddTicks(19), epoch.AddTicks(39)),
                token);

        var scope = RoutingConsumerSeed.Scope(host);
        var localInput = DateTime.SpecifyKind(
            epoch
                .AddHours(2)
                .AddTicks(10),
            DateTimeKind.Unspecified);

        // Act
        var before = await scope
            .AsOf(epoch.AddTicks(9))
            .Edges
            .LongCountAsync(token);

        var start = await scope
            .AsOf(epoch.AddTicks(10))
            .Edges
            .LongCountAsync(token);

        var lastTick = await scope
            .AsOf(epoch.AddTicks(29))
            .Edges
            .LongCountAsync(token);

        var end = await scope
            .AsOf(epoch.AddTicks(30))
            .Edges
            .LongCountAsync(token);

        var converted = scope.AsOf(localInput);
        var inputOnce = await converted
            .ReachableFrom(1)
            .ToListAsync(token);

        var offset = await scope
            .AsOf(new DateTimeOffset(epoch.AddTicks(10)))
            .Edges
            .LongCountAsync(token);

        var structural = await converted
            .Structural()
            .Edges
            .LongCountAsync(token);

        var stored = await host
            .LinkWindows
            .AsNoTracking()
            .SingleAsync(token);

        // Assert
        Assert.Equal(0L, before);
        Assert.Equal(1L, start);
        Assert.Equal(1L, lastTick);
        Assert.Equal(0L, end);
        Assert.Equal(
            4L,
            Assert.Single(inputOnce)
                .Key);

        Assert.Equal(1L, offset);
        Assert.Equal(1L, structural);
        Assert.Equal(epoch.AddTicks(10), stored.StartUtc);
        Assert.Equal(epoch.AddTicks(30), stored.EndUtc);
        Assert.Equal(DateTimeKind.Utc, stored.StartUtc!.Value.Kind);
        Assert.Empty(host.ChangeTracker.Entries());
    }

    /// <summary>
    /// Unions and splits canonical windows while an empty replacement retains Host owner and identity.
    /// </summary>
    [Theory]
    [MemberData(nameof(PublicMutationContractTests.Targets), MemberType = typeof(PublicMutationContractTests))]
    public async Task AvailabilityUnionSplitEmptyAndNoopPreserveOwnerAndVersions(
        string target
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        var epoch = RoutingConsumerSeed.Epoch;
        await using var database = await _fixture.CreateAsync(target, token, initializeScim: false);
        await using var host = RoutingConsumerSeed.Context(database);
        await RoutingConsumerSeed.SeedAsync(host, token, RoutingConsumerSeed.Link(11, 1, 4));
        await using var transaction = await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, token);
        var writer = RoutingConsumerSeed.Writer(host);
        var edge = writer.Edge(11);
        await edge.Availability.ReplaceAsync(RoutingConsumerSeed.Windows(epoch, epoch.AddHours(2)), token);
        var before = await edge.ReadVersionAsync(token);

        // Act
        var noop = await edge
            .IfVersion(before)
            .Availability
            .ExtendAsync(
                RoutingConsumerSeed.Windows(epoch.AddMinutes(10), epoch.AddMinutes(20)),
                token);

        var same = await edge.ReadVersionAsync(token);
        await edge.Availability.ExtendAsync(RoutingConsumerSeed.Windows(epoch.AddHours(2), epoch.AddHours(3)), token);
        await new RoutingService(host).CloseAsync(
            11,
            RoutingConsumerSeed.Windows(epoch.AddHours(1), epoch.AddHours(2)),
            token);

        var split = await host
            .LinkWindows
            .AsNoTracking()
            .OrderBy(row => row.StartUtc)
            .ToListAsync(token);

        await edge.Availability.ReplaceAsync(GraphWindowSet.Empty, token);
        var unavailable = await RoutingConsumerSeed
            .Scope(host)
            .AsOf(epoch)
            .Edges
            .LongCountAsync(token);

        var retained = await host
            .Links
            .AsNoTracking()
            .SingleAsync(token);

        var after = await edge.ReadVersionAsync(token);
        var stale = await Record.ExceptionAsync(() => edge
            .IfVersion(before)
            .Availability
            .ReplaceAsync(GraphWindowSet.Empty, token));

        // Assert
        Assert.Equal(GraphChangeOutcome.Unchanged, noop.Outcome);
        Assert.Equal(before.Export(), same.Export());
        Assert.Equal(2, split.Count);
        Assert.Equal(epoch, split[0].StartUtc);
        Assert.Equal(epoch.AddHours(1), split[0].EndUtc);
        Assert.Equal(epoch.AddHours(2), split[1].StartUtc);
        Assert.Equal(epoch.AddHours(3), split[1].EndUtc);
        Assert.Equal(0L, unavailable);
        Assert.Equal(11L, retained.Id);
        Assert.Equal("link-11", retained.Label);
        Assert.NotEqual(before.Export(), after.Export());
        Assert.IsType<GraphMutationRejectedException>(stale);
        Assert.Equal(
            1L,
            await RoutingConsumerSeed
                .Scope(host)
                .Edges
                .LongCountAsync(token));
    }

    /// <summary>
    /// Filters both endpoint populations and composed paths without deleting structural participation.
    /// </summary>
    [Theory]
    [MemberData(nameof(PublicMutationContractTests.Targets), MemberType = typeof(PublicMutationContractTests))]
    public async Task NodeAvailabilityControlsPopulationRelationsAndWeightedViews(
        string target
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        var epoch = RoutingConsumerSeed.Epoch;
        await using var database = await _fixture.CreateAsync(target, token, initializeScim: false);
        await using var host = RoutingConsumerSeed.Context(database);
        await RoutingConsumerSeed.SeedAsync(
            host,
            token,
            RoutingConsumerSeed.Link(11, 1, 2),
            RoutingConsumerSeed.Link(12, 2, 4),
            RoutingConsumerSeed.Link(13, 1, 4, 9));

        await using var transaction = await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, token);
        await RoutingConsumerSeed
            .Writer(host)
            .Node(2)
            .Availability
            .ReplaceAsync(GraphWindowSet.Empty, token);

        var view = RoutingConsumerSeed
            .Scope(host)
            .AsOf(epoch);

        // Act
        var nodes = await view.Nodes.ToListAsync(token);
        var edges = await view.Edges.ToListAsync(token);
        var reached = await view
            .ReachableFrom(1)
            .ToListAsync(token);

        var pairs = await view
            .ConnectionsFrom(node => node.Key == 1)
            .ToListAsync(token);

        var weighted = await view
            .WithCosts(RoutingGraph.Cost)
            .PathsBetween(1, 4)
            .MinimumAsync(token);

        var structural = await view
            .Structural()
            .WithCosts(RoutingGraph.Cost)
            .PathsBetween(1, 4)
            .MinimumAsync(token);

        // Assert
        Assert.DoesNotContain(nodes, node => node.Key == 2);
        Assert.Equal(
            13L,
            Assert.Single(edges)
                .Key);

        Assert.Equal(
            4L,
            Assert.Single(reached)
                .Key);

        Assert.Equal(
            4L,
            Assert.Single(pairs)
                .Target.Key);

        Assert.Equal(9L, weighted.Path!.Cost);
        Assert.Equal(2L, structural.Path!.Cost);
        Assert.Equal(
            6,
            await host
                .Stops
                .AsNoTracking()
                .CountAsync(token));
    }

    /// <summary>
    /// Rule-local exceptions cut only their own contribution and replacement applies explicit clear actions.
    /// </summary>
    [Theory]
    [MemberData(nameof(PublicMutationContractTests.Targets), MemberType = typeof(PublicMutationContractTests))]
    public async Task RecurrenceExceptionsAreLocalAndClearActionsPreserveHostCalendarRows(
        string target
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        var epoch = RoutingConsumerSeed.Epoch;
        await using var database = await _fixture.CreateAsync(target, token, initializeScim: false);
        await using var host = RoutingConsumerSeed.Context(database);
        await RoutingConsumerSeed.SeedAsync(host, token, RoutingConsumerSeed.Link(11, 1, 4));
        await using var transaction = await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, token);
        await RoutingConsumerSeed
            .Writer(host)
            .Edge(11)
            .Availability
            .ReplaceAsync(GraphWindowSet.Empty, token);

        host.UtcRules.AddRange(
            new RoutingUtcRule
            {
                Id = 31,
                LinkId = 11,
                StartUtc = epoch,
                EndUtc = epoch.AddHours(1),
                Period = TimeSpan.FromDays(1),
                Count = 2,
            },
            new RoutingUtcRule
            {
                Id = 32,
                LinkId = 11,
                StartUtc = epoch.AddMinutes(15),
                EndUtc = epoch.AddMinutes(45),
                Period = TimeSpan.FromDays(1),
                Count = 1,
            });

        host.UtcExceptions.Add(
            new RoutingUtcExceptionRow
            {
                RuleId = 31,
                StartUtc = epoch.AddMinutes(10),
                EndUtc = epoch.AddMinutes(50),
            });

        host.CalendarRules.Add(
            new RoutingCalendarRule
            {
                Id = 41,
                LinkId = 11,
                AnchorUtc = epoch,
                Day = 1,
                ZoneId = "UTC",
                LocalStart = TimeSpan.FromHours(2),
                WindowDuration = TimeSpan.FromHours(1),
                Count = 1,
            });

        host.CalendarExceptions.Add(
            new RoutingCalendarExceptionRow
            {
                RuleId = 41,
                StartUtc = epoch
                    .AddHours(2)
                    .AddMinutes(10),
                EndUtc = epoch
                    .AddHours(2)
                    .AddMinutes(20),
            });

        await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, token);
        host.ChangeTracker.Clear();
        var scope = RoutingConsumerSeed.Scope(host);

        // Act
        var cut = await scope
            .AsOf(epoch.AddMinutes(12))
            .Edges
            .LongCountAsync(token);

        var sibling = await scope
            .AsOf(epoch.AddMinutes(20))
            .Edges
            .LongCountAsync(token);

        var next = await scope
            .AsOf(
                epoch
                    .AddDays(1)
                    .AddMinutes(20))
            .Edges
            .LongCountAsync(token);

        var calendar = await scope
            .AsOf(
                epoch
                    .AddHours(2)
                    .AddMinutes(5))
            .Edges
            .LongCountAsync(token);

        var calendarCut = await scope
            .AsOf(
                epoch
                    .AddHours(2)
                    .AddMinutes(15))
            .Edges
            .LongCountAsync(token);

        await RoutingConsumerSeed
            .Writer(host)
            .Edge(11)
            .Availability
            .ReplaceAsync(GraphWindowSet.Empty, token);

        var storedCalendar = await host
            .CalendarRules
            .AsNoTracking()
            .SingleAsync(token);

        // Assert
        Assert.Equal(0L, cut);
        Assert.Equal(1L, sibling);
        Assert.Equal(1L, next);
        Assert.Equal(1L, calendar);
        Assert.Equal(0L, calendarCut);
        Assert.Empty(
            await host
                .UtcRules
                .AsNoTracking()
                .ToListAsync(token));

        Assert.Empty(
            await host
                .UtcExceptions
                .AsNoTracking()
                .ToListAsync(token));

        Assert.Empty(
            await host
                .CalendarExceptions
                .AsNoTracking()
                .ToListAsync(token));

        Assert.False(storedCalendar.Enabled);
        Assert.Equal("UTC", storedCalendar.ZoneId);
        Assert.Equal(
            1,
            await host
                .Links
                .AsNoTracking()
                .CountAsync(token));
    }

    /// <summary>Calendar missing-day policies retain the requested phase through February and March.</summary>
    [Theory]
    [MemberData(nameof(PublicMutationContractTests.Targets), MemberType = typeof(PublicMutationContractTests))]
    public async Task CalendarMonthEndPolicyIsExplicitAndDoesNotDrift(
        string target
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        var epoch = RoutingConsumerSeed.Epoch;
        await using var database = await _fixture.CreateAsync(target, token, initializeScim: false);
        await using var host = RoutingConsumerSeed.Context(database);
        await RoutingConsumerSeed.SeedAsync(
            host,
            token,
            RoutingConsumerSeed.Link(11, 1, 2),
            RoutingConsumerSeed.Link(12, 1, 4));

        await using var transaction = await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, token);
        var writer = RoutingConsumerSeed.Writer(host);
        await writer
            .Edge(11)
            .Availability
            .ReplaceAsync(GraphWindowSet.Empty, token);

        await writer
            .Edge(12)
            .Availability
            .ReplaceAsync(GraphWindowSet.Empty, token);

        host.CalendarRules.AddRange(
            new RoutingCalendarRule
            {
                Id = 31,
                LinkId = 11,
                AnchorUtc = epoch,
                Day = 31,
                MissingDay = GraphMissingDay.Skip,
                WindowDuration = TimeSpan.FromHours(1),
                Count = 3,
            },
            new RoutingCalendarRule
            {
                Id = 32,
                LinkId = 12,
                AnchorUtc = epoch,
                Day = 31,
                MissingDay = GraphMissingDay.LastDay,
                WindowDuration = TimeSpan.FromHours(1),
                Count = 3,
            });

        await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, token);
        host.ChangeTracker.Clear();
        var scope = RoutingConsumerSeed.Scope(host);

        // Act
        var february = await scope
            .AsOf(
                new DateTime(
                    2026,
                    2,
                    28,
                    0,
                    30,
                    0,
                    DateTimeKind.Utc))
            .Edges
            .ToListAsync(token);

        var marchEarly = await scope
            .AsOf(
                new DateTime(
                    2026,
                    3,
                    28,
                    0,
                    30,
                    0,
                    DateTimeKind.Utc))
            .Edges
            .LongCountAsync(token);

        var march = await scope
            .AsOf(
                new DateTime(
                    2026,
                    3,
                    31,
                    0,
                    30,
                    0,
                    DateTimeKind.Utc))
            .Edges
            .ToListAsync(token);

        // Assert
        Assert.Equal(
            12L,
            Assert.Single(february)
                .Key);

        Assert.Equal(0L, marchEarly);
        Assert.Equal(
            new long[] { 11, 12 },
            march
                .Select(edge => edge.Key)
                .Order());
    }

    /// <summary>
    /// Captures only initial-to-final AsOf reachability and rolls every provisional write back with its Host.
    /// </summary>
    [Theory]
    [MemberData(nameof(PublicMutationContractTests.Targets), MemberType = typeof(PublicMutationContractTests))]
    public async Task TemporalGroupNetDeltaAndOuterRollbackUseOneExplicitView(
        string target
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        var epoch = RoutingConsumerSeed.Epoch;
        await using var database = await _fixture.CreateAsync(target, token, initializeScim: false);
        await using var host = RoutingConsumerSeed.Context(database);
        await RoutingConsumerSeed.SeedAsync(
            host,
            token,
            RoutingConsumerSeed.Link(11, 1, 2),
            RoutingConsumerSeed.Link(12, 2, 4));

        await using var transaction = await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, token);
        var writer = RoutingConsumerSeed.Writer(host);
        List<(long Source, long Target)> removed = [];
        long added = -1;
        var delta = writer
            .ReachabilityDelta()
            .AsOf(epoch)
            .Sources(node => node.Key == 1);

        // Act
        await writer
            .WithReachabilityDelta(delta)
            .ExecuteAsync(
                async (group, cancellation) =>
                {
                    await group
                        .Edge(12)
                        .Availability
                        .ReplaceAsync(GraphWindowSet.Empty, cancellation);

                    await group
                        .Edge(11)
                        .Availability
                        .ReplaceAsync(GraphWindowSet.Empty, cancellation);

                    await group
                        .Edge(11)
                        .Availability
                        .ReplaceAsync(GraphWindowSet.Unbounded, cancellation);
                },
                async (effects, cancellation) =>
                {
                    added = await effects.Reachability!.Added.LongCountAsync(cancellation);
                    var changes = await effects.Reachability.Removed.ToListAsync(cancellation);
                    removed = changes
                        .Select(change => (change.Source.Key, change.Target.Key))
                        .ToList();
                },
                token);

        var unavailable = await RoutingConsumerSeed
            .Scope(host)
            .AsOf(epoch)
            .ReachableFrom(1)
            .ToListAsync(token);

        await transaction.RollbackAsync(token);
        await using var observer = RoutingConsumerSeed.Context(database);
        await using var readTransaction = await observer.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            token);

        var restored = await RoutingConsumerSeed
            .Scope(observer)
            .AsOf(epoch)
            .ReachableFrom(1)
            .ToListAsync(token);

        // Assert
        Assert.Equal(0L, added);
        Assert.Equal((1L, 4L), Assert.Single(removed));
        Assert.Equal(
            2L,
            Assert.Single(unavailable)
                .Key);

        Assert.Equal(
            new long[] { 2, 4 },
            restored
                .Select(node => node.Key)
                .Order());
    }

    /// <summary>
    /// A controlled Host save publishes feature data through the retained graph boundary and rejects bad state.
    /// </summary>
    [Theory]
    [MemberData(nameof(PublicMutationContractTests.Targets), MemberType = typeof(PublicMutationContractTests))]
    public async Task ControlledHostSaveValidatesFinalDurationAndPreservesFailedAtomicState(
        string target
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, token, initializeScim: false);
        await using var host = RoutingConsumerSeed.Context(database);
        await RoutingConsumerSeed.SeedAsync(host, token, RoutingConsumerSeed.Link(11, 1, 4));
        await using var transaction = await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, token);
        var link = await host.Links.SingleAsync(token);
        link.Duration = TimeSpan.FromSeconds(9);
        await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, token);
        var expected = RoutingConsumerSeed.Epoch.AddSeconds(9);
        var changed = await RoutingConsumerSeed
            .Journey(host)
            .DepartAt(RoutingConsumerSeed.Epoch)
            .EarliestArrivalAsync(token);

        link.Duration = TimeSpan.FromTicks(-1);

        // Act
        var rejected = await Record.ExceptionAsync(() => host.SaveGraphHostChangesAsync(host.SaveChangesAsync, token));
        host.ChangeTracker.Clear();
        var stored = await host
            .Links
            .AsNoTracking()
            .SingleAsync(token);

        var recovered = await RoutingConsumerSeed
            .Journey(host)
            .DepartAt(RoutingConsumerSeed.Epoch)
            .EarliestArrivalAsync(token);

        // Assert
        Assert.Equal(expected, changed.Journey!.ArrivalUtc);
        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(rejected)
                .Reason);

        Assert.Equal(TimeSpan.FromSeconds(9), stored.Duration);
        Assert.Equal(expected, recovered.Journey!.ArrivalUtc);
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    /// <summary>
    /// Uses declared gap and fold policies in persisted calendar journeys without a local clock resolver.
    /// </summary>
    [Theory]
    [MemberData(nameof(PublicMutationContractTests.Targets), MemberType = typeof(PublicMutationContractTests))]
    public async Task CalendarGapAndFoldPoliciesSelectLiteralUTCDepartures(
        string target
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, token, initializeScim: false);
        await using var host = RoutingConsumerSeed.Context(database);
        await RoutingConsumerSeed.SeedAsync(
            host,
            token,
            RoutingConsumerSeed.Link(11, 1, 2, seconds: 0),
            RoutingConsumerSeed.Link(12, 1, 3, seconds: 0),
            RoutingConsumerSeed.Link(13, 1, 4, seconds: 0),
            RoutingConsumerSeed.Link(14, 1, 5, seconds: 0));

        await using var transaction = await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, token);
        var writer = RoutingConsumerSeed.Writer(host);

        foreach (var key in new long[] { 11, 12, 13, 14 })
        {
            await writer
                .Edge(key)
                .Availability
                .ReplaceAsync(GraphWindowSet.Empty, token);
        }

        var marchAnchor = new DateTime(
            2026,
            3,
            1,
            0,
            0,
            0,
            DateTimeKind.Utc);

        var octoberAnchor = new DateTime(
            2026,
            10,
            1,
            0,
            0,
            0,
            DateTimeKind.Utc);

        host.CalendarRules.AddRange(
            new RoutingCalendarRule
            {
                Id = 31,
                LinkId = 11,
                ZoneId = "Europe/Berlin",
                AnchorUtc = marchAnchor,
                Day = 29,
                LocalStart = TimeSpan.FromMinutes(150),
                WindowDuration = TimeSpan.FromMinutes(10),
                Gap = GraphClockGap.SkipOccurrence,
                Count = 1,
            },
            new RoutingCalendarRule
            {
                Id = 32,
                LinkId = 12,
                ZoneId = "Europe/Berlin",
                AnchorUtc = marchAnchor,
                Day = 29,
                LocalStart = TimeSpan.FromMinutes(150),
                WindowDuration = TimeSpan.FromMinutes(10),
                Gap = GraphClockGap.ShiftForward,
                Count = 1,
            },
            new RoutingCalendarRule
            {
                Id = 33,
                LinkId = 13,
                ZoneId = "Europe/Berlin",
                AnchorUtc = octoberAnchor,
                Day = 25,
                LocalStart = TimeSpan.FromMinutes(150),
                WindowDuration = TimeSpan.FromMinutes(10),
                Fold = GraphClockFold.Earlier,
                Count = 1,
            },
            new RoutingCalendarRule
            {
                Id = 34,
                LinkId = 14,
                ZoneId = "Europe/Berlin",
                AnchorUtc = octoberAnchor,
                Day = 25,
                LocalStart = TimeSpan.FromMinutes(150),
                WindowDuration = TimeSpan.FromMinutes(10),
                Fold = GraphClockFold.Later,
                Count = 1,
            });

        await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, token);
        host.ChangeTracker.Clear();
        var march = new DateTime(
            2026,
            3,
            29,
            0,
            0,
            0,
            DateTimeKind.Utc);

        var october = new DateTime(
            2026,
            10,
            25,
            0,
            0,
            0,
            DateTimeKind.Utc);

        // Act
        var skipped = await RoutingConsumerSeed
            .Journey(host, target: 2)
            .DepartNoEarlierThan(march)
            .ArrivalNoLaterThan(march.AddHours(3))
            .ExistsAsync(token);

        var shifted = await RoutingConsumerSeed
            .Journey(host, target: 3)
            .DepartNoEarlierThan(march)
            .ArrivalNoLaterThan(march.AddHours(3))
            .EarliestArrivalAsync(token);

        var earlier = await RoutingConsumerSeed
            .Journey(host)
            .DepartNoEarlierThan(october)
            .ArrivalNoLaterThan(october.AddHours(3))
            .EarliestArrivalAsync(token);

        var later = await RoutingConsumerSeed
            .Journey(host, target: 5)
            .DepartNoEarlierThan(october)
            .ArrivalNoLaterThan(october.AddHours(3))
            .EarliestArrivalAsync(token);

        // Assert
        Assert.False(skipped);
        Assert.Equal(march.AddMinutes(90), shifted.Journey!.FirstDepartureUtc);
        Assert.Equal(october.AddMinutes(30), earlier.Journey!.FirstDepartureUtc);
        Assert.Equal(october.AddMinutes(90), later.Journey!.FirstDepartureUtc);
        Assert.Equal(TimeSpan.Zero, shifted.Journey.Duration);
    }
}
