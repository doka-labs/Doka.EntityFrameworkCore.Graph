namespace Doka.Graph.Providers.Tests;

/// <summary>Builds one literal graph whose independent routes expose identity, costs and time behavior.</summary>
internal static class ProviderSeed
{
    internal static DateTime Epoch { get; } = new(
        2026,
        1,
        1,
        0,
        0,
        0,
        DateTimeKind.Utc);

    internal static GraphScope<long, long, long> Scope(
        ProviderContext host
    ) => host
        .Graph<ProviderGraph>()
        .InGraph(1L)
        .Structural();

    internal static GraphMutationWriter<long, long, long> Writer(
        ProviderContext host
    ) => Scope(host)
        .Mutations();

    internal static ProviderEdge Edge(
        long id,
        long source,
        long target,
        long cost = 1,
        decimal fare = 1m,
        long balance = 1,
        int seconds = 1
    ) => new()
    {
        Id = id,
        Source = source,
        Target = target,
        Label = "edge-" + id,
        Cost = cost,
        Fare = fare,
        Balance = balance,
        Duration = TimeSpan.FromSeconds(seconds),
    };

    internal static GraphWindowSet Windows(
        DateTime? start,
        DateTime? end
    ) => GraphWindowSet.Create([new GraphTimeWindow(start, end)]);

    internal static async Task InitializeAsync(
        ProviderContext host,
        CancellationToken cancellationToken,
        params ProviderEdge[] edges
    )
    {
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        await Scope(host)
            .Maintenance()
            .RebuildAsync(cancellationToken);

        // WHY: Ordinary Host saves preserve proof authority; explicit maintenance establishes the empty root first.
        await Scope(host)
            .Maintenance()
            .InitializePrivateProofsAsync(cancellationToken);

        host.Nodes.AddRange(
            Enumerable
                .Range(1, 6)
                .Select(id => new ProviderNode
                {
                    Id = id,
                    Name = "node-" + id,
                }));

        host.NodeWindows.AddRange(
            Enumerable
                .Range(1, 6)
                .Select(id => new ProviderNodeWindow { NodeId = id }));

        host.Edges.AddRange(edges);
        host.EdgeWindows.AddRange(edges.Select(edge => new ProviderEdgeWindow { EdgeId = edge.Id }));
        host.Sections.AddRange(
            edges.Select(edge => new ProviderDurationSection
            {
                EdgeId = edge.Id,
                Kind = GraphDurationSectionKind.Constant,
                BaseDuration = edge.Duration,
                OriginUtc = Epoch,
            }));

        host.Inputs.AddRange(
            new ProviderBulkInput
            {
                Id = 1,
                EdgeId = 101,
                Source = 5,
                Target = 6,
                Correlation = "first",
            },
            new ProviderBulkInput
            {
                Id = 2,
                EdgeId = 102,
                Source = 5,
                Target = 6,
                Correlation = "second",
            });

        await ProviderExplicitKeys.SaveAsync<ProviderEdge>(
            host,
            () => host.SaveGraphHostChangesAsync(host.SaveChangesAsync, cancellationToken),
            cancellationToken);

        await transaction.CommitAsync(cancellationToken);
        host.ChangeTracker.Clear();
    }

    internal static GraphJourneyQuery<long, long, long> Journey(
        ProviderContext host,
        JourneyWaiting? waiting = null,
        GraphDurations? durations = null
    ) => Scope(host)
        .JourneysBetween(
            1,
            4,
            durations ?? ProviderGraph.Fixed,
            GraphEdgeAvailabilityRule.AtDeparture,
            waiting ?? JourneyWaiting.Forbidden);
}
