namespace Doka.Graph.Consumer.Tests;

public sealed partial class RoutingTemporalConsumerTests
{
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

        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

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

        var storedStops = await host
            .Stops
            .AsNoTracking()
            .CountAsync(cancellationToken);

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
        Assert.Equal(6, storedStops);
    }

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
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

        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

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
}
