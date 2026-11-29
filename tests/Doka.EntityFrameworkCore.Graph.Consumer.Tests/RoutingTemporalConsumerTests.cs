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
    public async Task LongCountAsync_AsOfHalf_OpenBoundariesAndUtcInputAreDistinctFromStructural(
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

        await RoutingConsumerSeed
            .Writer(host)
            .Edge(11)
            .Availability
            .ReplaceAsync(
                RoutingConsumerSeed.Windows(epoch.AddTicks(19), epoch.AddTicks(39)),
                cancellationToken);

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
            .LongCountAsync(cancellationToken);

        var start = await scope
            .AsOf(epoch.AddTicks(10))
            .Edges
            .LongCountAsync(cancellationToken);

        var lastTick = await scope
            .AsOf(epoch.AddTicks(29))
            .Edges
            .LongCountAsync(cancellationToken);

        var end = await scope
            .AsOf(epoch.AddTicks(30))
            .Edges
            .LongCountAsync(cancellationToken);

        var converted = scope.AsOf(localInput);
        var inputOnce = await converted
            .ReachableFrom(1)
            .ToListAsync(cancellationToken);

        var offset = await scope
            .AsOf(new DateTimeOffset(epoch.AddTicks(10)))
            .Edges
            .LongCountAsync(cancellationToken);

        var structural = await converted
            .Structural()
            .Edges
            .LongCountAsync(cancellationToken);

        var stored = await host
            .LinkWindows
            .AsNoTracking()
            .SingleAsync(cancellationToken);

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
    public async Task ExtendAsync_Availability_UnionSplitEmptyAndNoopPreserveOwnerAndVersions(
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

        var writer = RoutingConsumerSeed.Writer(host);
        var edge = writer.Edge(11);
        await edge.Availability.ReplaceAsync(RoutingConsumerSeed.Windows(epoch, epoch.AddHours(2)), cancellationToken);
        var before = await edge.ReadVersionAsync(cancellationToken);

        // Act
        var noop = await edge
            .IfVersion(before)
            .Availability
            .ExtendAsync(
                RoutingConsumerSeed.Windows(epoch.AddMinutes(10), epoch.AddMinutes(20)),
                cancellationToken);

        var same = await edge.ReadVersionAsync(cancellationToken);
        await edge.Availability.ExtendAsync(
            RoutingConsumerSeed.Windows(epoch.AddHours(2), epoch.AddHours(3)),
            cancellationToken);

        await new RoutingService(host).CloseAsync(
            11,
            RoutingConsumerSeed.Windows(epoch.AddHours(1), epoch.AddHours(2)),
            cancellationToken);

        var split = await host
            .LinkWindows
            .AsNoTracking()
            .OrderBy(row => row.StartUtc)
            .ToListAsync(cancellationToken);

        await edge.Availability.ReplaceAsync(GraphWindowSet.Empty, cancellationToken);
        var unavailable = await RoutingConsumerSeed
            .Scope(host)
            .AsOf(epoch)
            .Edges
            .LongCountAsync(cancellationToken);

        var retained = await host
            .Links
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        var after = await edge.ReadVersionAsync(cancellationToken);
        var stale = await Record.ExceptionAsync(() => edge
            .IfVersion(before)
            .Availability
            .ReplaceAsync(GraphWindowSet.Empty, cancellationToken));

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
                .LongCountAsync(cancellationToken));
    }

    /// <summary>
    /// Filters both endpoint populations and composed paths without deleting structural participation.
    /// </summary>
    [Theory]
    [MemberData(nameof(PublicMutationContractTests.Targets), MemberType = typeof(PublicMutationContractTests))]
    public async Task ToListAsync_NodeAvailability_ControlsPopulationRelationsAndWeightedViews(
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
            RoutingConsumerSeed.Link(11, 1, 2),
            RoutingConsumerSeed.Link(12, 2, 4),
            RoutingConsumerSeed.Link(13, 1, 4, 9));

        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        await RoutingConsumerSeed
            .Writer(host)
            .Node(2)
            .Availability
            .ReplaceAsync(GraphWindowSet.Empty, cancellationToken);

        var view = RoutingConsumerSeed
            .Scope(host)
            .AsOf(epoch);

        // Act
        var nodes = await view.Nodes.ToListAsync(cancellationToken);
        var edges = await view.Edges.ToListAsync(cancellationToken);
        var reached = await view
            .ReachableFrom(1)
            .ToListAsync(cancellationToken);

        var pairs = await view
            .ConnectionsFrom(node => node.Key == 1)
            .ToListAsync(cancellationToken);

        var weighted = await view
            .WithCosts(RoutingGraph.Cost)
            .PathsBetween(1, 4)
            .MinimumAsync(cancellationToken);

        var structural = await view
            .Structural()
            .WithCosts(RoutingGraph.Cost)
            .PathsBetween(1, 4)
            .MinimumAsync(cancellationToken);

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
                .CountAsync(cancellationToken));
    }

    /// <summary>
    /// Rule-local exceptions cut only their own contribution and replacement applies explicit clear actions.
    /// </summary>
    [Theory]
    [MemberData(nameof(PublicMutationContractTests.Targets), MemberType = typeof(PublicMutationContractTests))]
    public async Task LongCountAsync_RecurrenceExceptions_AreLocalAndClearActionsPreserveHostCalendarRows(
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

        await RoutingConsumerSeed
            .Writer(host)
            .Edge(11)
            .Availability
            .ReplaceAsync(GraphWindowSet.Empty, cancellationToken);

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

        await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, cancellationToken);
        host.ChangeTracker.Clear();
        var scope = RoutingConsumerSeed.Scope(host);

        // Act
        var cut = await scope
            .AsOf(epoch.AddMinutes(12))
            .Edges
            .LongCountAsync(cancellationToken);

        var sibling = await scope
            .AsOf(epoch.AddMinutes(20))
            .Edges
            .LongCountAsync(cancellationToken);

        var next = await scope
            .AsOf(
                epoch
                    .AddDays(1)
                    .AddMinutes(20))
            .Edges
            .LongCountAsync(cancellationToken);

        var calendar = await scope
            .AsOf(
                epoch
                    .AddHours(2)
                    .AddMinutes(5))
            .Edges
            .LongCountAsync(cancellationToken);

        var calendarCut = await scope
            .AsOf(
                epoch
                    .AddHours(2)
                    .AddMinutes(15))
            .Edges
            .LongCountAsync(cancellationToken);

        await RoutingConsumerSeed
            .Writer(host)
            .Edge(11)
            .Availability
            .ReplaceAsync(GraphWindowSet.Empty, cancellationToken);

        var storedCalendar = await host
            .CalendarRules
            .AsNoTracking()
            .SingleAsync(cancellationToken);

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
                .ToListAsync(cancellationToken));

        Assert.Empty(
            await host
                .UtcExceptions
                .AsNoTracking()
                .ToListAsync(cancellationToken));

        Assert.Empty(
            await host
                .CalendarExceptions
                .AsNoTracking()
                .ToListAsync(cancellationToken));

        Assert.False(storedCalendar.Enabled);
        Assert.Equal("UTC", storedCalendar.ZoneId);
        Assert.Equal(
            1,
            await host
                .Links
                .AsNoTracking()
                .CountAsync(cancellationToken));
    }

    /// <summary>Calendar missing-day policies retain the requested phase through February and March.</summary>
    [Theory]
    [MemberData(nameof(PublicMutationContractTests.Targets), MemberType = typeof(PublicMutationContractTests))]
    public async Task ToListAsync_CalendarMonth_EndPolicyIsExplicitAndDoesNotDrift(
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
            RoutingConsumerSeed.Link(11, 1, 2),
            RoutingConsumerSeed.Link(12, 1, 4));

        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var writer = RoutingConsumerSeed.Writer(host);
        await writer
            .Edge(11)
            .Availability
            .ReplaceAsync(GraphWindowSet.Empty, cancellationToken);

        await writer
            .Edge(12)
            .Availability
            .ReplaceAsync(GraphWindowSet.Empty, cancellationToken);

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

        await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, cancellationToken);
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
            .ToListAsync(cancellationToken);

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
            .LongCountAsync(cancellationToken);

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
            .ToListAsync(cancellationToken);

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
    public async Task ExecuteAsync_TemporalGroupNetDeltaAndOuterRollback_UseOneExplicitView(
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
            RoutingConsumerSeed.Link(11, 1, 2),
            RoutingConsumerSeed.Link(12, 2, 4));

        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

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
                async (group, callbackCancellationToken) =>
                {
                    await group
                        .Edge(12)
                        .Availability
                        .ReplaceAsync(GraphWindowSet.Empty, callbackCancellationToken);

                    await group
                        .Edge(11)
                        .Availability
                        .ReplaceAsync(GraphWindowSet.Empty, callbackCancellationToken);

                    await group
                        .Edge(11)
                        .Availability
                        .ReplaceAsync(GraphWindowSet.Unbounded, callbackCancellationToken);
                },
                async (effects, callbackCancellationToken) =>
                {
                    added = await effects.Reachability!.Added.LongCountAsync(callbackCancellationToken);
                    var changes = await effects.Reachability.Removed.ToListAsync(callbackCancellationToken);
                    removed = changes
                        .Select(change => (change.Source.Key, change.Target.Key))

                        // WHY: Keep this eager materialization explicit instead of using a spread.
                        // ReSharper disable once UseCollectionExpression
                        .ToList();
                },
                cancellationToken);

        var unavailable = await RoutingConsumerSeed
            .Scope(host)
            .AsOf(epoch)
            .ReachableFrom(1)
            .ToListAsync(cancellationToken);

        await transaction.RollbackAsync(cancellationToken);
        await using var observer = RoutingConsumerSeed.Context(database);
        await using var readTransaction = await observer.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var restored = await RoutingConsumerSeed
            .Scope(observer)
            .AsOf(epoch)
            .ReachableFrom(1)
            .ToListAsync(cancellationToken);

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
    public async Task SaveGraphHostChangesAsync_ControlledHost_SaveValidatesFinalDurationAndPreservesFailedAtomicState(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeScim: false);
        await using var host = RoutingConsumerSeed.Context(database);
        await RoutingConsumerSeed.SeedAsync(host, cancellationToken, RoutingConsumerSeed.Link(11, 1, 4));
        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var link = await host.Links.SingleAsync(cancellationToken);
        link.Duration = TimeSpan.FromSeconds(9);
        await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, cancellationToken);
        var expected = RoutingConsumerSeed.Epoch.AddSeconds(9);
        var changed = await RoutingConsumerSeed
            .Journey(host)
            .DepartAt(RoutingConsumerSeed.Epoch)
            .EarliestArrivalAsync(cancellationToken);

        link.Duration = TimeSpan.FromTicks(-1);

        // Act
        var rejected =
            await Record.ExceptionAsync(() => host.SaveGraphHostChangesAsync(host.SaveChangesAsync, cancellationToken));

        host.ChangeTracker.Clear();
        var stored = await host
            .Links
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        var recovered = await RoutingConsumerSeed
            .Journey(host)
            .DepartAt(RoutingConsumerSeed.Epoch)
            .EarliestArrivalAsync(cancellationToken);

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
    public async Task ExistsAsync_CalendarGapAndFoldPolicies_SelectLiteralUtcDepartures(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeScim: false);
        await using var host = RoutingConsumerSeed.Context(database);
        await RoutingConsumerSeed.SeedAsync(
            host,
            cancellationToken,
            RoutingConsumerSeed.Link(11, 1, 2, seconds: 0),
            RoutingConsumerSeed.Link(12, 1, 3, seconds: 0),
            RoutingConsumerSeed.Link(13, 1, 4, seconds: 0),
            RoutingConsumerSeed.Link(14, 1, 5, seconds: 0));

        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var writer = RoutingConsumerSeed.Writer(host);

        foreach (var key in new long[] { 11, 12, 13, 14 })
        {
            await writer
                .Edge(key)
                .Availability
                .ReplaceAsync(GraphWindowSet.Empty, cancellationToken);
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

        await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, cancellationToken);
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
            .ExistsAsync(cancellationToken);

        var shifted = await RoutingConsumerSeed
            .Journey(host, target: 3)
            .DepartNoEarlierThan(march)
            .ArrivalNoLaterThan(march.AddHours(3))
            .EarliestArrivalAsync(cancellationToken);

        var earlier = await RoutingConsumerSeed
            .Journey(host)
            .DepartNoEarlierThan(october)
            .ArrivalNoLaterThan(october.AddHours(3))
            .EarliestArrivalAsync(cancellationToken);

        var later = await RoutingConsumerSeed
            .Journey(host, target: 5)
            .DepartNoEarlierThan(october)
            .ArrivalNoLaterThan(october.AddHours(3))
            .EarliestArrivalAsync(cancellationToken);

        // Assert
        Assert.False(skipped);
        Assert.Equal(march.AddMinutes(90), shifted.Journey!.FirstDepartureUtc);
        Assert.Equal(october.AddMinutes(30), earlier.Journey!.FirstDepartureUtc);
        Assert.Equal(october.AddMinutes(90), later.Journey!.FirstDepartureUtc);
        Assert.Equal(TimeSpan.Zero, shifted.Journey.Duration);
    }
}
