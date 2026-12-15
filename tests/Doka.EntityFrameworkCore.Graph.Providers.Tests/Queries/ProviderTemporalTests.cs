namespace Doka.Graph.Providers.Tests;

/// <summary>Checks persisted availability, recurrence and temporal query behavior through public contracts.</summary>
public sealed class ProviderTemporalTests
{
    private readonly ProviderDatabaseFixture _fixture;

    public ProviderTemporalTests(
        ProviderDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Preserves half-open boundaries and retained owner identity after availability becomes empty.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task ExtendAsync_AvailabilityWindows_UnionSplitAndEmptyWithoutDeletingTheOriginal(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var epoch = ProviderSeed.Epoch;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await ProviderSeed.InitializeAsync(host, cancellationToken, ProviderSeed.Edge(11, 1, 4));
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        var edge = ProviderSeed
            .Writer(host)
            .Edge(11);

        await edge.Availability.ReplaceAsync(ProviderSeed.Windows(epoch, epoch.AddHours(1)), cancellationToken);

        // Act
        await edge.Availability.ExtendAsync(
            ProviderSeed.Windows(epoch.AddHours(1), epoch.AddHours(3)),
            cancellationToken);

        await edge.Availability.WithdrawAsync(
            ProviderSeed.Windows(epoch.AddHours(1), epoch.AddHours(2)),
            cancellationToken);

        var split = await host
            .EdgeWindows
            .AsNoTracking()
            .OrderBy(row => row.StartUtc)
            .ToListAsync(cancellationToken);

        var firstStart = await ProviderSeed
            .Scope(host)
            .AsOf(epoch)
            .Edges
            .LongCountAsync(cancellationToken);

        var firstEnd = await ProviderSeed
            .Scope(host)
            .AsOf(epoch.AddHours(1))
            .Edges
            .LongCountAsync(cancellationToken);

        var secondStart = await ProviderSeed
            .Scope(host)
            .AsOf(epoch.AddHours(2))
            .Edges
            .LongCountAsync(cancellationToken);

        await edge.Availability.ReplaceAsync(GraphWindowSet.Empty, cancellationToken);
        var unavailable = await ProviderSeed
            .Scope(host)
            .AsOf(epoch)
            .Edges
            .LongCountAsync(cancellationToken);

        var structural = await ProviderSeed
            .Scope(host)
            .Edges
            .LongCountAsync(cancellationToken);

        var owner = await host
            .Edges
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        // Assert
        Assert.Equal(2, split.Count);
        Assert.Equal(epoch, split[0].StartUtc);
        Assert.Equal(epoch.AddHours(1), split[0].EndUtc);
        Assert.Equal(epoch.AddHours(2), split[1].StartUtc);
        Assert.Equal(epoch.AddHours(3), split[1].EndUtc);
        Assert.Equal(1L, firstStart);
        Assert.Equal(0L, firstEnd);
        Assert.Equal(1L, secondStart);
        Assert.Equal(0L, unavailable);
        Assert.Equal(1L, structural);
        Assert.Equal(11L, owner.Id);
        Assert.Equal("edge-11", owner.Label);
        Assert.Empty(host.ChangeTracker.Entries());
    }

    /// <summary>Applies node availability to populations, transitive sets and weighted paths under one view.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task ToListAsync_NodeAvailability_FiltersEachTemporalResultFamilyWithoutStructuralDeletion(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var epoch = ProviderSeed.Epoch;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await ProviderSeed.InitializeAsync(
            host,
            cancellationToken,
            ProviderSeed.Edge(11, 1, 2),
            ProviderSeed.Edge(12, 2, 4),
            ProviderSeed.Edge(13, 1, 4, cost: 9));

        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        await ProviderSeed
            .Writer(host)
            .Node(2)
            .Availability
            .ReplaceAsync(GraphWindowSet.Empty, cancellationToken);

        var view = ProviderSeed
            .Scope(host)
            .AsOf(epoch);

        // Act
        var nodes = await view.Nodes.ToListAsync(cancellationToken);
        var edges = await view.Edges.ToListAsync(cancellationToken);
        var reachable = await view
            .ReachableFrom(1)
            .ToListAsync(cancellationToken);

        var minimum = await view
            .WithCosts(ProviderGraph.Cost)
            .PathsBetween(1, 4)
            .MinimumAsync(cancellationToken);

        var structural = await view
            .Structural()
            .WithCosts(ProviderGraph.Cost)
            .PathsBetween(1, 4)
            .MinimumAsync(cancellationToken);

        var retainedNodes = await host
            .Nodes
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
            Assert.Single(reachable)
                .Key);

        Assert.Equal(9L, minimum.Path!.Cost);
        Assert.Equal(2L, structural.Path!.Cost);
        Assert.Equal(6, retainedNodes);
    }

    /// <summary>
    /// Keeps a rule-local exception separate from sibling contributions and clears declared rules explicitly.
    /// </summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task LongCountAsync_RecurrenceExceptionsAndReplacement_FollowExplicitOwnerRules(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var epoch = ProviderSeed.Epoch;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await ProviderSeed.InitializeAsync(host, cancellationToken, ProviderSeed.Edge(11, 1, 4));
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        await ProviderSeed
            .Writer(host)
            .Edge(11)
            .Availability
            .ReplaceAsync(GraphWindowSet.Empty, cancellationToken);

        AddOverlappingRules(host, epoch);
        await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, cancellationToken);
        host.ChangeTracker.Clear();
        var graph = ProviderSeed.Scope(host);

        // Act
        var cut = await graph
            .AsOf(epoch.AddMinutes(12))
            .Edges
            .LongCountAsync(cancellationToken);

        var sibling = await graph
            .AsOf(epoch.AddMinutes(20))
            .Edges
            .LongCountAsync(cancellationToken);

        var nextDay = await graph
            .AsOf(
                epoch
                    .AddDays(1)
                    .AddMinutes(5))
            .Edges
            .LongCountAsync(cancellationToken);

        await ProviderSeed
            .Writer(host)
            .Edge(11)
            .Availability
            .ReplaceAsync(ProviderSeed.Windows(epoch.AddHours(2), epoch.AddHours(3)), cancellationToken);

        var rules = await host
            .UtcRules
            .AsNoTracking()
            .CountAsync(cancellationToken);

        var oldTime = await graph
            .AsOf(epoch.AddMinutes(5))
            .Edges
            .LongCountAsync(cancellationToken);

        var newTime = await graph
            .AsOf(epoch.AddHours(2))
            .Edges
            .LongCountAsync(cancellationToken);

        var retainedEdges = await host
            .Edges
            .AsNoTracking()
            .CountAsync(cancellationToken);

        // Assert
        Assert.Equal(0L, cut);
        Assert.Equal(1L, sibling);
        Assert.Equal(1L, nextDay);
        Assert.Equal(0, rules);
        Assert.Equal(0L, oldTime);
        Assert.Equal(1L, newTime);
        Assert.Equal(1, retainedEdges);
    }

    /// <summary>Adds two daily rules on edge 11 and an exception that cuts only the first rule.</summary>
    private static void AddOverlappingRules(
        ProviderContext host,
        DateTime epoch
    )
    {
        host.UtcRules.AddRange(
            new ProviderUtcRule
            {
                Id = 31,
                EdgeId = 11,
                StartUtc = epoch,
                EndUtc = epoch.AddHours(1),
                Period = TimeSpan.FromDays(1),
                Count = 2,
            },
            new ProviderUtcRule
            {
                Id = 32,
                EdgeId = 11,
                StartUtc = epoch.AddMinutes(15),
                EndUtc = epoch.AddMinutes(45),
                Period = TimeSpan.FromDays(1),
                Count = 1,
            });

        host.RuleExceptions.Add(
            new ProviderRuleException
            {
                RuleId = 31,
                StartUtc = epoch.AddMinutes(10),
                EndUtc = epoch.AddMinutes(50),
            });
    }
}
