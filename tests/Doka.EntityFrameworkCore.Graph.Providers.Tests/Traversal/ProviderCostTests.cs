namespace Doka.Graph.Providers.Tests;

/// <summary>Checks exact weighted public queries and setters independently of native decimal arithmetic.</summary>
public sealed class ProviderCostTests
{
    private readonly ProviderDatabaseFixture _fixture;

    public ProviderCostTests(
        ProviderDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>
    /// Finds literal integer and fractional optima and resolves equal cost by the minimum edge count.
    /// </summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task MinimumAsync_ExactLongAndDecimalCosts_KeepCostThenHopOrder(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await ProviderSeed.InitializeAsync(
            host,
            cancellationToken,
            ProviderSeed.Edge(11, 1, 2, 2, 0.1m),
            ProviderSeed.Edge(12, 2, 4, 3, 0.2m),
            ProviderSeed.Edge(13, 1, 4, 5, 0.3m));

        await using var transaction = await host.Database.BeginTransactionAsync(
            database.Target.ReadIsolation,
            cancellationToken);

        var scope = ProviderSeed.Scope(host);

        // Act
        var integer = await scope
            .WithCosts(ProviderGraph.Cost)
            .PathsBetween(1, 4)
            .MinimumAsync(cancellationToken);

        var fraction = await scope
            .WithCosts(ProviderGraph.Fare)
            .PathsBetween(1, 4)
            .MinimumAsync(cancellationToken);

        var indirect = await scope
            .WhereTraversalEdges(edge => edge.Key != 13)
            .WithCosts(ProviderGraph.Fare)
            .PathsBetween(1, 4)
            .MinimumAsync(cancellationToken);

        var absent = await scope
            .WithCosts(ProviderGraph.Cost)
            .PathsBetween(5, 4)
            .MinimumAsync(cancellationToken);

        // Assert
        Assert.Equal(5L, integer.Path!.Cost);
        Assert.Equal(
            13L,
            Assert.Single(integer.Path.Path)
                .Edge.Key);

        Assert.Equal(0.3m, fraction.Path!.Cost);
        Assert.Equal(
            13L,
            Assert.Single(fraction.Path.Path)
                .Edge.Key);

        Assert.Equal(0.3m, indirect.Path!.Cost);
        Assert.Equal(new long[] { 11, 12 }, indirect.Path.Path.Select(step => step.Edge.Key));
        Assert.False(absent.TryGetPath(out _));
        Assert.Empty(host.ChangeTracker.Entries());
    }

    /// <summary>Distinguishes a relevant negative cycle from an unreachable cycle in the same graph.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task MinimumAsync_SignedCosts_ReportOnlyTargetRelevantUnboundedMinima(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await ProviderSeed.InitializeAsync(
            host,
            cancellationToken,
            ProviderSeed.Edge(11, 1, 2, balance: 1),
            ProviderSeed.Edge(12, 2, 3, balance: -2),
            ProviderSeed.Edge(13, 3, 2, balance: 0),
            ProviderSeed.Edge(14, 3, 4, balance: 2));

        await using var transaction = await host.Database.BeginTransactionAsync(
            database.Target.ReadIsolation,
            cancellationToken);

        var costs = ProviderSeed
            .Scope(host)
            .WithCosts(ProviderGraph.Balance);

        // Act
        var cycle = await costs
            .PathsBetween(1, 4)
            .MinimumAsync(cancellationToken);

        var isolated = await costs
            .PathsBetween(5, 6)
            .MinimumAsync(cancellationToken);

        var finite = await ProviderSeed
            .Scope(host)
            .WhereTraversalEdges(edge => edge.Key != 13)
            .WithCosts(ProviderGraph.Balance)
            .PathsBetween(1, 4)
            .MinimumAsync(cancellationToken);

        // Assert
        Assert.Equal(GraphSignedCostOutcome.NoFiniteMinimum, cycle.Outcome);
        Assert.Null(cycle.Path);
        Assert.Equal(GraphSignedCostOutcome.NoRoute, isolated.Outcome);
        Assert.Equal(GraphSignedCostOutcome.Found, finite.Outcome);
        Assert.Equal(1L, finite.Path!.Cost);
        Assert.Equal(new long[] { 11, 12, 14 }, finite.Path.Path.Select(step => step.Edge.Key));
    }

    /// <summary>
    /// Preserves exact cost setters, no-op versions and Host rollback without touching tracked entities.
    /// </summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task SetAsync_CostSetters_AreExactConditionalAndRollbackWithTheHost(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await ProviderSeed.InitializeAsync(host, cancellationToken, ProviderSeed.Edge(11, 1, 4));
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        var edge = ProviderSeed
            .Writer(host)
            .Edge(11);

        var original = await edge.ReadVersionAsync(cancellationToken);

        // WHY: The SQL Server Host keeps EF's default decimal(18,2) fare column, which cannot hold this long scale;
        // the rejection of such a value is covered by ProviderCostScaleTests.
        var fare = database.Target.IsSqlServer
            ? 0.12m
            : 0.1234567890123456789m;

        // Act
        var noChange = await edge
            .IfVersion(original)
            .WithCosts(ProviderGraph.Cost)
            .SetAsync(1L, cancellationToken);

        var unchanged = await edge.ReadVersionAsync(cancellationToken);
        await edge
            .IfVersion(original)
            .WithCosts(ProviderGraph.Cost)
            .SetAsync(9007199254740993L, cancellationToken);

        await edge
            .WithCosts(ProviderGraph.Fare)
            .SetAsync(fare, cancellationToken);

        await edge
            .WithCosts(ProviderGraph.Balance)
            .SetAsync(-9L, cancellationToken);

        var stale = await Record.ExceptionAsync(() => edge
            .IfVersion(original)
            .WithCosts(ProviderGraph.Cost)
            .SetAsync(9007199254740993L, cancellationToken));

        var changed = await host
            .Edges
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        await transaction.RollbackAsync(cancellationToken);
        await using var observer = database.CreateContext();
        var restored = await observer
            .Edges
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        // Assert
        Assert.Equal(GraphChangeOutcome.Unchanged, noChange.Outcome);
        Assert.Equal(original.Export(), unchanged.Export());
        Assert.Equal(9007199254740993L, changed.Cost);
        Assert.Equal(fare, changed.Fare);
        Assert.Equal(-9L, changed.Balance);
        Assert.IsType<GraphMutationRejectedException>(stale);
        Assert.Equal(1L, restored.Cost);
        Assert.Equal(1m, restored.Fare);
        Assert.Equal(1L, restored.Balance);
        Assert.Empty(host.ChangeTracker.Entries());
    }
}
