namespace Doka.Graph.Consumer.Tests;

public sealed partial class RoutingTemporalConsumerTests
{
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
        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        await RoutingConsumerSeed
            .Writer(host)
            .Edge(11)
            .Availability
            .ReplaceAsync(RoutingConsumerSeed.Windows(epoch.AddTicks(19), epoch.AddTicks(39)), cancellationToken);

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

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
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
        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        await RoutingConsumerSeed
            .Writer(host)
            .Edge(11)
            .Availability
            .ReplaceAsync(GraphWindowSet.Empty, cancellationToken);

        AddLocalExceptionRules(host, epoch);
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

        var remainingUtcRules = await host
            .UtcRules
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        var remainingUtcExceptions = await host
            .UtcExceptions
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        var remainingCalendarExceptions = await host
            .CalendarExceptions
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        var remainingLinks = await host
            .Links
            .AsNoTracking()
            .CountAsync(cancellationToken);

        // Assert
        Assert.Equal(0L, cut);
        Assert.Equal(1L, sibling);
        Assert.Equal(1L, next);
        Assert.Equal(1L, calendar);
        Assert.Equal(0L, calendarCut);
        Assert.Empty(remainingUtcRules);
        Assert.Empty(remainingUtcExceptions);
        Assert.Empty(remainingCalendarExceptions);
        Assert.False(storedCalendar.Enabled);
        Assert.Equal("UTC", storedCalendar.ZoneId);
        Assert.Equal(1, remainingLinks);
    }

    private static void AddLocalExceptionRules(
        RoutingGraphContext host,
        DateTime epoch
    )
    {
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
    }
}
