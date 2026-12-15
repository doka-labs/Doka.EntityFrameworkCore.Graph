namespace Doka.Graph.Routing.Consumer;

/// <summary>Runs exact fares, availability changes and earliest journeys against the mapped routing graph.</summary>
public static class RoutingDemo
{
    internal static Task RunAsync(
        SampleDatabase database,
        TextWriter output,
        CancellationToken cancellationToken
    ) => RunAsync(database.ConnectionString, database.Version, output, cancellationToken);

    /// <summary>Runs the same routing demonstration used by Main in a caller-owned empty schema.</summary>
    /// <param name="connectionString">The connection to an empty schema owned by the caller.</param>
    /// <param name="version">The qualified native server version.</param>
    /// <param name="output">The borrowed destination for exact fare and journey results.</param>
    /// <param name="cancellationToken">The signal for ordinary demonstration work.</param>
    /// <returns>Completion after the availability and fare changes have committed.</returns>
    public static async Task RunAsync(
        string connectionString,
        MySqlServerVersion version,
        TextWriter output,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(output);
        cancellationToken.ThrowIfCancellationRequested();
        var options = new DbContextOptionsBuilder<RoutingGraphContext>().UseMySql(
                connectionString,
                version,
                provider => provider.UseGraphs())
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

        // WHY: Show snapshot costs, explicit journey options, and mutations within one borrowed Host transaction;
        // moving phases into separate owners would hide the consistency boundary taught by this demonstration.
        var service = new RoutingService(host);
        var cheap = await service.CheapestAsync(1, 4, ready, cancellationToken);
        await PrintFareAsync(output, "Cheapest route at 08:00 UTC", cheap, cancellationToken);
        var early = await service.EarliestAsync(
            1,
            4,
            ready,
            null,
            null,
            null,
            null,
            cancellationToken);

        await PrintJourneyAsync(output, "Earliest journey", early, cancellationToken);

        await service.CloseAsync(
            12,
            GraphWindowSet.Create(
            [
                new GraphTimeWindow(ready, ready.AddHours(1)),
            ]),
            cancellationToken);

        await output.WriteLineAsync(
            "Closed link 12 for [08:00, 09:00) UTC; its identity and fare remain stored.".AsMemory(),
            cancellationToken);

        await PrintFareAsync(
            output,
            "Cheapest remaining route",
            await service.CheapestAsync(1, 4, ready, cancellationToken),
            cancellationToken);

        await PrintJourneyAsync(
            output,
            "Earliest remaining journey",
            await service.EarliestAsync(
                1,
                4,
                ready,
                null,
                null,
                null,
                null,
                cancellationToken),
            cancellationToken);

        await service.SetFareAsync(13, 0.25m, cancellationToken);
        await PrintFareAsync(
            output,
            "After setting link 13's fare",
            await service.CheapestAsync(1, 4, ready, cancellationToken),
            cancellationToken);

        await transaction.CommitAsync(cancellationToken);
    }

    private static async Task SeedAsync(
        DbContextOptions<RoutingGraphContext> options,
        DateTime ready,
        CancellationToken cancellationToken
    )
    {
        // WHY: The seed and its profile rows share one context and coordinated-save transaction; the fixed row data
        // remains beside that ownership instead of introducing helper state solely to split the initializer list.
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

    private static Task PrintFareAsync(
        TextWriter output,
        string label,
        GraphCostPathResult<long, long, long, decimal> result,
        CancellationToken cancellationToken
    )
    {
        var text = result.Path is { } path
            ? string.Create(
                CultureInfo.InvariantCulture,
                $"{label}: fare {path.Cost:0.00##########################}, {path.Count} links.")
            : $"{label}: {result.Outcome}.";

        return output.WriteLineAsync(text.AsMemory(), cancellationToken);
    }

    private static Task PrintJourneyAsync(
        TextWriter output,
        string label,
        GraphJourneyResult<long, long, long> result,
        CancellationToken cancellationToken
    )
    {
        var text = result.Journey is { } journey
            ? string.Create(
                CultureInfo.InvariantCulture,
                $"{label}: arrival {journey.ArrivalUtc:HH:mm} UTC, {journey.Count} links.")
            : $"{label}: {result.Outcome}.";

        return output.WriteLineAsync(text.AsMemory(), cancellationToken);
    }
}
