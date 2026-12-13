namespace Doka.Graph.Providers.Tests;

/// <summary>Checks ordered path ranges through each portable relational provider.</summary>
public sealed class ProviderPathWindowTests
{
    private readonly ProviderDatabaseFixture _fixture;

    /// <summary>Uses the shared server and an independent database per test.</summary>
    public ProviderPathWindowTests(
        ProviderDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task ShortestAsync_DescendingChain_RetainsTheStoredDirection(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var probe = await ProviderNativeCommandProbe.OpenAsync(database, cancellationToken);
        await using var host = database.CreateContext<WindowContext>(
            options => new WindowContext(options),
            sharedConnection: probe.Connection);

        await SeedAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            database.Target.ReadIsolation,
            cancellationToken);

        var before = probe.Capture();

        // Act
        var result = await host
            .Graph<GraphPathWindowScenario.WindowGraph>()
            .InGraph(7L)
            .Structural()
            .PathsBetween(24, 1)
            .ShortestAsync(cancellationToken);

        // Assert
        Assert.Equal(23, result.Path?.Count);
        Assert.InRange(
            probe
                .Capture()
                .Since(before)
                .Starts,
            1L,
            24L);
    }

    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task EarliestArrivalAsync_DescendingChain_RetainsTheStoredDirection(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var probe = await ProviderNativeCommandProbe.OpenAsync(database, cancellationToken);
        await using var host = database.CreateContext<WindowContext>(
            options => new WindowContext(options),
            sharedConnection: probe.Connection);

        await SeedAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            database.Target.ReadIsolation,
            cancellationToken);

        var before = probe.Capture();

        // Act
        var result = await host
            .Graph<GraphPathWindowScenario.WindowGraph>()
            .InGraph(7L)
            .JourneysBetween(
                24,
                1,
                GraphPathWindowScenario.Duration,
                GraphEdgeAvailabilityRule.AtDeparture,
                JourneyWaiting.Allow(null, null))
            .DepartAt(DateTime.UnixEpoch)
            .EarliestArrivalAsync(cancellationToken);

        // Assert
        Assert.Equal(23, result.Journey?.Count);
        Assert.Equal(TimeSpan.FromTicks(46), result.Journey?.Duration);
        Assert.InRange(
            probe
                .Capture()
                .Since(before)
                .Starts,
            1L,
            42L);
    }

    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task MinimumAsync_DescendingChain_IgnoresEdgesInOtherInstances(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var host = database.CreateContext<WindowContext>(options => new WindowContext(options));
        await SeedAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            database.Target.ReadIsolation,
            cancellationToken);

        // Act
        var result = await host
            .Graph<GraphPathWindowScenario.WindowGraph>()
            .InGraph(7L)
            .Structural()
            .WithCosts(GraphPathWindowScenario.PriceCosts)
            .PathsBetween(24, 1)
            .MinimumAsync(cancellationToken);

        // Assert
        Assert.Equal(23, result.Path?.Path.Count);
        Assert.Equal(46L, result.Path?.Cost);
    }

    private static async Task SeedAsync(
        WindowContext host,
        CancellationToken cancellationToken
    )
    {
        await host.Database.EnsureCreatedAsync(cancellationToken);
        var sql = host.GetService<ISqlGenerationHelper>();
        var instances = sql.DelimitIdentifier("WindowInstances");
        var nodes = sql.DelimitIdentifier("WindowNodes");
        var edges = sql.DelimitIdentifier("WindowEdges");

        // WHY: Only fixed table names and fixture constants enter the dialect-neutral seed.
        var insert = $"""
            INSERT INTO {instances} VALUES (7),(8);
            INSERT INTO {nodes} VALUES (7,1),(7,2),(7,3),(7,4),(7,5),(7,6),(7,7),(7,8),
                (7,9),(7,10),(7,11),(7,12),(7,13),(7,14),(7,15),(7,16),
                (7,17),(7,18),(7,19),(7,20),(7,21),(7,22),(7,23),(7,24),(8,1),(8,23);
            INSERT INTO {edges} VALUES (7,2,1,2),(7,3,2,2),(7,4,3,2),(7,5,4,2),(7,6,5,2),
                (7,7,6,2),(7,8,7,2),(7,9,8,2),(7,10,9,2),(7,11,10,2),(7,12,11,2),
                (7,13,12,2),(7,14,13,2),(7,15,14,2),(7,16,15,2),(7,17,16,2),(7,18,17,2),
                (7,19,18,2),(7,20,19,2),(7,21,20,2),(7,22,21,2),(7,23,22,2),(7,24,23,2),(8,23,1,0)
            """;

        await host.Database.ExecuteSqlRawAsync(insert, cancellationToken);
    }

    private sealed class WindowContext : DbContext
    {
        internal WindowContext(
            DbContextOptions<WindowContext> options
        )
            : base(options) { }

        protected override void OnModelCreating(
            ModelBuilder model
        ) => GraphPathWindowScenario.Configure(model);
    }
}
