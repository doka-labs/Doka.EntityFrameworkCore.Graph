namespace Doka.Graph.Routing.Consumer;

/// <summary>Runs exact fares, availability changes and earliest journeys against the mapped routing graph.</summary>
internal static class RoutingDemo
{
    internal static async Task RunAsync(
        SampleDatabase database,
        CancellationToken cancellationToken
    )
    {
        var options = new DbContextOptionsBuilder<RoutingGraphContext>()
            .UseMySql(database.ConnectionString, database.Version, provider => provider.UseGraphs())
            .Options;

        var ready = new DateTime(
            2030,
            1,
            1,
            8,
            0,
            0,
            DateTimeKind.Utc);

        await SeedAsync(options, ready, cancellationToken);
        await using var host = new RoutingGraphContext(options);
        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var service = new RoutingService(host);
        var cheap = await service.CheapestAsync(1, 4, ready, cancellationToken);
        PrintFare("Cheapest route at 08:00 UTC", cheap);
        var early = await service.EarliestAsync(
            1,
            4,
            ready,
            null,
            null,
            null,
            null,
            cancellationToken);

        PrintJourney("Earliest journey", early);

        await service.CloseAsync(
            12,
            GraphWindowSet.Create(
            [
                new GraphTimeWindow(ready, ready.AddHours(1)),
            ]),
            cancellationToken);

        Console.WriteLine("Closed link 12 for [08:00, 09:00) UTC; its identity and fare remain stored.");
        PrintFare("Cheapest remaining route", await service.CheapestAsync(1, 4, ready, cancellationToken));
        PrintJourney(
            "Earliest remaining journey",
            await service.EarliestAsync(
                1,
                4,
                ready,
                null,
                null,
                null,
                null,
                cancellationToken));

        await service.SetFareAsync(13, 0.25m, cancellationToken);
        PrintFare("After setting link 13's fare", await service.CheapestAsync(1, 4, ready, cancellationToken));
        await transaction.CommitAsync(cancellationToken);
    }

    private static async Task SeedAsync(
        DbContextOptions<RoutingGraphContext> options,
        DateTime ready,
        CancellationToken cancellationToken
    )
    {
        await using var host = new RoutingGraphContext(options);
        await host.Database.EnsureCreatedAsync(cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        await host
            .Graph<RoutingGraph>()
            .InGraph(1L)
            .Structural()
            .Maintenance()
            .RebuildAsync(cancellationToken);

        host.Stops.AddRange(
            new RoutingStop
            {
                Id = 1,
                Name = "Origin",
            },
            new RoutingStop
            {
                Id = 2,
                Name = "Interchange",
            },
            new RoutingStop
            {
                Id = 4,
                Name = "Destination",
            });

        host.StopWindows.AddRange(
            new RoutingStopWindow { StopId = 1 },
            new RoutingStopWindow { StopId = 2 },
            new RoutingStopWindow { StopId = 4 });

        var links = new[] { Link(11, 1, 2, 0.10m, 2), Link(12, 2, 4, 0.20m, 2), Link(13, 1, 4, 0.40m, 10) };

        host.Links.AddRange(links);

        foreach (var link in links)
        {
            host.LinkWindows.Add(new RoutingLinkWindow { LinkId = link.Id });
            host.Sections.Add(
                new RoutingDurationSection
                {
                    LinkId = link.Id,
                    Kind = GraphDurationSectionKind.Constant,
                    BaseDuration = link.Duration,
                    OriginUtc = ready,
                    ElapsedTicks = 1,
                });
        }

        await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, cancellationToken);
        await host
            .Graph<RoutingGraph>()
            .InGraph(1L)
            .Structural()
            .Maintenance()
            .InitializePrivateProofsAsync(cancellationToken);

        await transaction.CommitAsync(cancellationToken);
    }

    private static RoutingLink Link(
        long id,
        long source,
        long target,
        decimal fare,
        int minutes
    ) => new()
    {
        Id = id,
        Source = source,
        Target = target,
        Label = $"link-{id}",
        Cost = 1,
        Fare = fare,
        OptionalCost = 1,
        Duration = TimeSpan.FromMinutes(minutes),
        AvailabilityRule = GraphEdgeAvailabilityRule.AtDeparture,
    };

    private static void PrintFare(
        string label,
        GraphCostPathResult<long, long, long, decimal> result
    )
    {
        if (result.Path is not { } path)
        {
            Console.WriteLine($"{label}: {result.Outcome}.");

            return;
        }

        Console.WriteLine($"{label}: fare {path.Cost:0.00##########################}, {path.Count} links.");
    }

    private static void PrintJourney(
        string label,
        GraphJourneyResult<long, long, long> result
    )
    {
        if (result.Journey is not { } journey)
        {
            Console.WriteLine($"{label}: {result.Outcome}.");

            return;
        }

        Console.WriteLine($"{label}: arrival {journey.ArrivalUtc:HH:mm} UTC, {journey.Count} links.");
    }
}
