namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Checks narrow path windows and their handoff to the ordinary high-degree cursor.</summary>
public sealed class GraphPathWindowTests
{
    private readonly GraphDatabaseFixture _fixture;

    /// <summary>Creates path controls using isolated databases on the selected engines.</summary>
    public GraphPathWindowTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ShortestAsync_DeepChain_ReadsBoundedKeyRanges(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Doka.Graph.Testing.GraphPathWindowScenario.Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await SeedAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        using var observation = database.Probe.Observe();

        // Act
        var result = await host
            .Graph<Doka.Graph.Testing.GraphPathWindowScenario.WindowGraph>()
            .InGraph(7L)
            .Structural()
            .PathsBetween(1, 260)
            .ShortestAsync(cancellationToken);

        // Assert
        Assert.Equal(259, result.Path?.Count);
        Assert.InRange(database.Probe.Commands.Count(command =>
            command.Sql.Contains("FROM `WindowEdges`", StringComparison.Ordinal)), 1, 16);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task EarliestArrivalAsync_DeepChain_ReadsOneIncidentListPerStep(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Doka.Graph.Testing.GraphPathWindowScenario.Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await SeedAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        using var observation = database.Probe.Observe();

        // Act
        var result = await host
            .Graph<Doka.Graph.Testing.GraphPathWindowScenario.WindowGraph>()
            .InGraph(7L)
            .JourneysBetween(
                1, 260, Doka.Graph.Testing.GraphPathWindowScenario.Duration,
                GraphEdgeAvailabilityRule.AtDeparture, JourneyWaiting.Allow(null, null))
            .DepartAt(DateTime.UnixEpoch)
            .EarliestArrivalAsync(cancellationToken);

        // Assert
        Assert.Equal(259, result.Journey?.Count);
        Assert.Equal(TimeSpan.FromTicks(259), result.Journey?.Duration);
        Assert.InRange(database.Probe.Commands.Count(command =>
            command.Sql.Contains("FROM `WindowEdges`", StringComparison.Ordinal)), 1, 280);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task MinimumAsync_DeepChain_PreservesAnExactCheaperRouteAcrossPages(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Doka.Graph.Testing.GraphPathWindowScenario.Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await SeedAsync(host, cancellationToken);
        await host.Database.ExecuteSqlRawAsync("INSERT INTO WindowEdges VALUES (7,1,260,300)", cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        using var observation = database.Probe.Observe();

        // Act
        var result = await host
            .Graph<Doka.Graph.Testing.GraphPathWindowScenario.WindowGraph>()
            .InGraph(7L)
            .Structural()
            .WithCosts(Doka.Graph.Testing.GraphPathWindowScenario.Price)
            .PathsBetween(1, 260)
            .MinimumAsync(cancellationToken);

        // Assert
        Assert.Equal(259, result.Path?.Path.Count);
        Assert.Equal(259L, result.Path?.Cost);
        Assert.InRange(database.Probe.Commands.Count(command =>
            command.Sql.Contains("FROM `WindowEdges`", StringComparison.Ordinal)), 1, 16);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task MinimumAsync_SplitOrigin_ConsidersTheLastEdge(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Doka.Graph.Testing.GraphPathWindowScenario.Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await SeedAsync(host, cancellationToken);
        await host.Database.ExecuteSqlRawAsync(
            "INSERT INTO WindowEdges SELECT 7,5,Id,IF(Id=260,1,10) FROM WindowNodes WHERE Id>6",
            cancellationToken);

        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        // Act
        var result = await host
            .Graph<Doka.Graph.Testing.GraphPathWindowScenario.WindowGraph>()
            .InGraph(7L)
            .Structural()
            .WithCosts(Doka.Graph.Testing.GraphPathWindowScenario.Price)
            .PathsBetween(1, 260)
            .MinimumAsync(cancellationToken);

        // Assert
        Assert.Equal(5, result.Path?.Path.Count);
        Assert.Equal(5L, result.Path?.Cost);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task EarliestArrivalAsync_SplitOrigin_FindsTheLastDeparture(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Doka.Graph.Testing.GraphPathWindowScenario.Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await SeedAsync(host, cancellationToken);
        await host.Database.ExecuteSqlRawAsync(
            "INSERT INTO WindowEdges SELECT 7,5,Id,IF(Id=260,1,10) FROM WindowNodes WHERE Id>6",
            cancellationToken);

        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        // Act
        var result = await host
            .Graph<Doka.Graph.Testing.GraphPathWindowScenario.WindowGraph>()
            .InGraph(7L)
            .JourneysBetween(
                1, 260, Doka.Graph.Testing.GraphPathWindowScenario.Duration,
                GraphEdgeAvailabilityRule.AtDeparture, JourneyWaiting.Allow(null, null))
            .DepartAt(DateTime.UnixEpoch)
            .EarliestArrivalAsync(cancellationToken);

        // Assert
        Assert.Equal(5, result.Journey?.Count);
        Assert.Equal(TimeSpan.FromTicks(5), result.Journey?.Duration);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task MinimumAsync_NegativeCostBeyondThePath_RejectsTheEntireContract(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Doka.Graph.Testing.GraphPathWindowScenario.Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await SeedAsync(host, cancellationToken);
        await host.Database.ExecuteSqlRawAsync(
            "UPDATE WindowEdges SET Price=-1 WHERE Origin=259",
            cancellationToken);

        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        // Act
        var failure = await Assert.ThrowsAsync<GraphCostContractException>(() => host
            .Graph<Doka.Graph.Testing.GraphPathWindowScenario.WindowGraph>()
            .InGraph(7L)
            .Structural()
            .WithCosts(Doka.Graph.Testing.GraphPathWindowScenario.Price)
            .PathsBetween(1, 3)
            .MinimumAsync(cancellationToken));

        // Assert
        Assert.Equal(GraphCostFailureReason.NegativeValue, failure.CostReason);
    }

    private static async Task SeedAsync(
        NativeContext host,
        CancellationToken cancellationToken
    )
    {
        await host.Database.ExecuteSqlRawAsync("INSERT INTO WindowInstances VALUES (7)", cancellationToken);
        await host.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO WindowNodes (Scope, Id)
            WITH RECURSIVE seq(n) AS (SELECT 1 UNION ALL SELECT n+1 FROM seq WHERE n<260)
            SELECT 7,n FROM seq
            """,
            cancellationToken);

        await host.Database.ExecuteSqlRawAsync(
            "INSERT INTO WindowEdges SELECT 7,Id,Id+1,1 FROM WindowNodes WHERE Id<260",
            cancellationToken);
    }
}
