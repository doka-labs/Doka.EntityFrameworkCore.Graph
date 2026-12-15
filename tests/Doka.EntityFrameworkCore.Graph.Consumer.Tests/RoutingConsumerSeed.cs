namespace Doka.Graph.Consumer.Tests;

internal static class RoutingConsumerSeed
{
    internal static DateTime Epoch { get; } = new(
        2026,
        1,
        1,
        0,
        0,
        0,
        DateTimeKind.Utc);

    internal static RoutingGraphContext Context(
        ConsumerDatabase database
    ) => database.CreateContext<RoutingGraphContext>(options => new RoutingGraphContext(options));

    internal static GraphScope<long, long, long> Scope(
        RoutingGraphContext host
    ) => host
        .Graph<RoutingGraph>()
        .InGraph(1L)
        .Structural();

    internal static GraphMutationWriter<long, long, long> Writer(
        RoutingGraphContext host
    ) => Scope(host)
        .Mutations();

    internal static RoutingLink Link(
        long id,
        long source,
        long target,
        long cost = 1,
        decimal fare = 1m,
        long balance = 1,
        decimal adjustment = 1m,
        long? optional = 1,
        long seconds = 1,
        GraphEdgeAvailabilityRule rule = GraphEdgeAvailabilityRule.AtDeparture
    ) => new()
    {
        Id = id,
        Source = source,
        Target = target,
        Label = "link-" + id,
        Cost = cost,
        Fare = fare,
        Balance = balance,
        Adjustment = adjustment,
        OptionalCost = optional,
        Duration = TimeSpan.FromSeconds(seconds),
        AvailabilityRule = rule,
    };

    internal static GraphWindowSet Windows(
        DateTime? start,
        DateTime? end
    ) => GraphWindowSet.Create([new GraphTimeWindow(start, end)]);

    internal static async Task SeedAsync(
        RoutingGraphContext host,
        CancellationToken cancellationToken,
        params RoutingLink[] links
    )
    {
        await host.Database.EnsureCreatedAsync(cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        await Scope(host)
            .Maintenance()
            .RebuildAsync(cancellationToken);

        host.Stops.AddRange(
            Enumerable
                .Range(1, 6)
                .Select(id => new RoutingStop
                {
                    Id = id,
                    Name = "stop-" + id,
                }));

        host.StopWindows.AddRange(
            Enumerable
                .Range(1, 6)
                .Select(id => new RoutingStopWindow { StopId = id }));

        host.Links.AddRange(links);
        host.LinkWindows.AddRange(links.Select(link => new RoutingLinkWindow { LinkId = link.Id }));
        host.Sections.AddRange(
            links.Select(link => new RoutingDurationSection
            {
                LinkId = link.Id,
                Kind = GraphDurationSectionKind.Constant,
                BaseDuration = link.Duration,
                OriginUtc = Epoch,
                ElapsedTicks = 1,
            }));

        await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, cancellationToken);
        await Scope(host)
            .Maintenance()
            .InitializePrivateProofsAsync(cancellationToken);

        await transaction.CommitAsync(cancellationToken);
        host.ChangeTracker.Clear();
    }

    internal static GraphJourneyQuery<long, long, long> Journey(
        RoutingGraphContext host,
        long source = 1,
        long target = 4,
        JourneyWaiting? waiting = null,
        GraphDurations? durations = null
    ) => Scope(host)
        .JourneysBetween(
            source,
            target,
            durations ?? RoutingGraph.Fixed,
            GraphEdgeAvailabilityRule.AtDeparture,
            waiting ?? JourneyWaiting.Forbidden);
}
