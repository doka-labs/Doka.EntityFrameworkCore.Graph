namespace Doka.Graph.Consumer.Tests;

public sealed partial class RoutingTemporalConsumerTests
{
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

        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var writer = RoutingConsumerSeed.Writer(host);

        foreach (var key in new long[] { 11, 12, 13, 14 })
        {
            await writer
                .Edge(key)
                .Availability
                .ReplaceAsync(GraphWindowSet.Empty, cancellationToken);
        }

        host.CalendarRules.AddRange(ClockTransitionRules());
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

    private static RoutingCalendarRule[] ClockTransitionRules()
    {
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

        return
        [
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
            },
        ];
    }
}
