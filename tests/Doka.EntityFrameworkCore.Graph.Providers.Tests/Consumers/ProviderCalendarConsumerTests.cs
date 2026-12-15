namespace Doka.Graph.Providers.Tests;

/// <summary>Exercises persisted routing calendar rules through native public consumer boundaries.</summary>
public sealed class ProviderCalendarConsumerTests
{
    private static readonly DateTime s_epoch = new(
        2026,
        1,
        1,
        0,
        0,
        0,
        DateTimeKind.Utc);

    private static readonly DateTime s_marchMonthEnd = new(
        2026,
        3,
        31,
        0,
        0,
        0,
        DateTimeKind.Utc);

    private static readonly DateTime s_februaryMonthEndRead = new(
        2026,
        2,
        28,
        0,
        30,
        0,
        DateTimeKind.Utc);

    private static readonly DateTime s_marchBeforeMonthEndRead = new(
        2026,
        3,
        28,
        0,
        30,
        0,
        DateTimeKind.Utc);

    private static readonly DateTime s_marchAnchor = new(
        2026,
        3,
        1,
        0,
        0,
        0,
        DateTimeKind.Utc);

    private static readonly DateTime s_octoberAnchor = new(
        2026,
        10,
        1,
        0,
        0,
        0,
        DateTimeKind.Utc);

    private static readonly DateTime s_marchDstDay = new(
        2026,
        3,
        29,
        0,
        0,
        0,
        DateTimeKind.Utc);

    private static readonly DateTime s_octoberDstDay = new(
        2026,
        10,
        25,
        0,
        0,
        0,
        DateTimeKind.Utc);

    private readonly ProviderDatabaseFixture _fixture;

    public ProviderCalendarConsumerTests(
        ProviderDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Month-end policies retain their phase, isolate exceptions and honor the Host clear action.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task ToListAsync_Month_EndRulesPreservePhaseExceptionsAndHostCalendarIdentity(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var host = database.CreateContext<RoutingGraphContext>(options => new RoutingGraphContext(options));
        await SeedAsync(host, 2, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        var march = s_marchMonthEnd;
        AddMonthEndRules(host, march);
        await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, cancellationToken);
        host.ChangeTracker.Clear();
        var scope = host
            .Graph<RoutingGraph>()
            .InGraph(1L)
            .Structural();

        // Act
        var february = await scope
            .AsOf(s_februaryMonthEndRead)
            .Edges
            .ToListAsync(cancellationToken);

        var marchEarly = await scope
            .AsOf(s_marchBeforeMonthEndRead)
            .Edges
            .LongCountAsync(cancellationToken);

        var siblings = await scope
            .AsOf(march.AddMinutes(15))
            .Edges
            .ToListAsync(cancellationToken);

        var marchEnd = await scope
            .AsOf(march.AddMinutes(30))
            .Edges
            .ToListAsync(cancellationToken);

        var clear = await scope
            .Mutations()
            .Edge(12)
            .Availability
            .ReplaceAsync(GraphWindowSet.Empty, cancellationToken);

        var retained = await host
            .CalendarRules
            .AsNoTracking()
            .SingleAsync(rule => rule.Id == 32, cancellationToken);

        var exceptions = await host.CalendarExceptions.CountAsync(window => window.RuleId == 32, cancellationToken);
        var afterClear = await scope
            .AsOf(march.AddMinutes(30))
            .Edges
            .ToListAsync(cancellationToken);

        var originals = await host.Links.CountAsync(cancellationToken);

        // Assert
        Assert.Equal(
            12L,
            Assert.Single(february)
                .Key);

        Assert.Equal(0L, marchEarly);
        Assert.Equal(
            11L,
            Assert.Single(siblings)
                .Key);

        Assert.Equal(
            new long[] { 11, 12 },
            marchEnd
                .Select(edge => edge.Key)
                .Order());

        Assert.Equal(GraphChangeOutcome.Changed, clear.Outcome);
        AssertClearedLastDayRule(retained);
        Assert.Equal(0, exceptions);
        Assert.Equal(
            11L,
            Assert.Single(afterClear)
                .Key);

        Assert.Equal(2, originals);
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    /// <summary>Explicit gap/fold policies and rule-local exceptions select literal UTC service departures.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task EarliestAsync_CalendarDstRulesAndExceptions_SelectExactNativeRoutingServiceDepartures(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var host = database.CreateContext<RoutingGraphContext>(options => new RoutingGraphContext(options));
        await SeedAsync(host, 4, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        var march = s_marchDstDay;
        var october = s_octoberDstDay;
        AddDstRules(host, march);
        await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, cancellationToken);
        host.ChangeTracker.Clear();
        var service = new RoutingService(host);

        // Act
        var skipped = await service.EarliestAsync(
            1,
            2,
            march,
            march.AddHours(3),
            march.AddHours(3),
            null,
            null,
            cancellationToken);

        var shifted = await service.EarliestAsync(
            1,
            3,
            march,
            march.AddHours(3),
            march.AddHours(3),
            null,
            null,
            cancellationToken);

        var earlier = await service.EarliestAsync(
            1,
            4,
            october,
            october.AddHours(3),
            october.AddHours(3),
            null,
            null,
            cancellationToken);

        var later = await service.EarliestAsync(
            1,
            5,
            october,
            october.AddHours(3),
            october.AddHours(3),
            null,
            null,
            cancellationToken);

        // Assert
        Assert.Null(skipped.Journey);
        Assert.Equal(march.AddMinutes(95), shifted.Journey!.FirstDepartureUtc);
        Assert.Equal(march.AddMinutes(95), shifted.Journey.ArrivalUtc);
        Assert.Equal(october.AddMinutes(30), earlier.Journey!.FirstDepartureUtc);
        Assert.Equal(october.AddMinutes(90), later.Journey!.FirstDepartureUtc);
        Assert.Equal(TimeSpan.Zero, shifted.Journey.Duration);
        Assert.Equal(
            12L,
            Assert.Single(shifted.Journey)
                .Edge.Key);

        Assert.Equal(
            13L,
            Assert.Single(earlier.Journey)
                .Edge.Key);

        Assert.Equal(
            14L,
            Assert.Single(later.Journey)
                .Edge.Key);

        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    /// <summary>Adds two month-end rules on day 31, skipping or using the last day, and one March exception.</summary>
    private static void AddMonthEndRules(
        RoutingGraphContext host,
        DateTime march
    )
    {
        host.CalendarRules.AddRange(
            Rule(
                31,
                11,
                s_epoch,
                31,
                "UTC",
                TimeSpan.Zero,
                count: 3),
            Rule(
                32,
                12,
                s_epoch,
                31,
                "UTC",
                TimeSpan.Zero,
                GraphMissingDay.LastDay,
                count: 3));

        host.CalendarExceptions.Add(
            new RoutingCalendarExceptionRow
            {
                RuleId = 32,
                StartUtc = march.AddMinutes(10),
                EndUtc = march.AddMinutes(20),
            });
    }

    /// <summary>Adds Berlin rules in the spring gap and autumn fold, plus an exception on the shifted rule.</summary>
    private static void AddDstRules(
        RoutingGraphContext host,
        DateTime march
    )
    {
        var skippedRule = Rule(31, 11, s_marchAnchor, 29, "Europe/Berlin", TimeSpan.FromMinutes(150));
        var shiftedRule = Rule(32, 12, s_marchAnchor, 29, "Europe/Berlin", TimeSpan.FromMinutes(150));
        var earlierRule = Rule(33, 13, s_octoberAnchor, 25, "Europe/Berlin", TimeSpan.FromMinutes(150));
        var laterRule = Rule(34, 14, s_octoberAnchor, 25, "Europe/Berlin", TimeSpan.FromMinutes(150));
        shiftedRule.Gap = GraphClockGap.ShiftForward;
        laterRule.Fold = GraphClockFold.Later;
        host.CalendarRules.AddRange(skippedRule, shiftedRule, earlierRule, laterRule);
        host.CalendarExceptions.Add(
            new RoutingCalendarExceptionRow
            {
                RuleId = 32,
                StartUtc = march.AddMinutes(90),
                EndUtc = march.AddMinutes(95),
            });
    }

    private static void AssertClearedLastDayRule(
        RoutingCalendarRule retained
    )
    {
        Assert.False(retained.Enabled);
        Assert.Equal(32L, retained.Id);
        Assert.Equal(12L, retained.LinkId);
        Assert.Equal(31, retained.Day);
        Assert.Equal("UTC", retained.ZoneId);
        Assert.Equal(GraphMissingDay.LastDay, retained.MissingDay);
    }

    private static RoutingCalendarRule Rule(
        long id,
        long link,
        DateTime anchor,
        int day,
        string zone,
        TimeSpan start,
        GraphMissingDay missing = GraphMissingDay.Skip,
        long count = 1
    ) => new()
    {
        Id = id,
        LinkId = link,
        AnchorUtc = anchor,
        Day = day,
        ZoneId = zone,
        LocalStart = start,
        WindowDuration = TimeSpan.FromHours(1),
        MissingDay = missing,
        Gap = GraphClockGap.SkipOccurrence,
        Fold = GraphClockFold.Earlier,
        GeneratedWindow = GraphGeneratedWindowPolicy.SkipOccurrence,
        Count = count,
    };

    private static async Task SeedAsync(
        RoutingGraphContext host,
        int linkCount,
        CancellationToken cancellationToken
    )
    {
        await host.Database.EnsureCreatedAsync(cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        var maintenance = host
            .Graph<RoutingGraph>()
            .InGraph(1L)
            .Structural()
            .Maintenance();

        await maintenance.RebuildAsync(cancellationToken);
        await maintenance.InitializePrivateProofsAsync(cancellationToken);

        for (var index = 1; index <= linkCount + 1; index++)
        {
            host.Stops.Add(
                new RoutingStop
                {
                    Id = index,
                    Name = "stop-" + index.ToString(CultureInfo.InvariantCulture),
                });

            host.StopWindows.Add(new RoutingStopWindow { StopId = index });
        }

        for (var index = 0; index < linkCount; index++)
        {
            var id = 11L + index;
            host.Links.Add(
                new RoutingLink
                {
                    Id = id,
                    Source = 1,
                    Target = index + 2,
                    Cost = 1,
                    Fare = 1m,
                    Balance = 1,
                    Adjustment = 1m,
                    OptionalCost = 1,
                    Duration = TimeSpan.Zero,
                    Label = "calendar-" + id.ToString(CultureInfo.InvariantCulture),
                    AvailabilityRule = GraphEdgeAvailabilityRule.AtDeparture,
                });

            // WHY: No finite link windows are imported; only the declared calendar contributions admit travel.
            host.Sections.Add(
                new RoutingDurationSection
                {
                    LinkId = id,
                    Kind = GraphDurationSectionKind.Constant,
                    BaseDuration = TimeSpan.Zero,
                    OriginUtc = s_epoch,
                    ElapsedTicks = 1,
                });
        }

        await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        host.ChangeTracker.Clear();
    }
}
