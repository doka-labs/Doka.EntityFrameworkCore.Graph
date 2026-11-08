using Doka.Graph.Testing;

namespace Doka.Graph.Providers.Tests;

/// <summary>Checks adjacency candidate identity through public APIs on each portable native provider.</summary>
public sealed class ProviderAdjacencyReadRegressionTests
{
    private static readonly long[] s_expectedProviderAdjacencyReadRegression1 = new[] { 1L };
    private readonly ProviderDatabaseFixture _fixture;

    public ProviderAdjacencyReadRegressionTests(
        ProviderDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Exercises complete frontier continuation across several bounded original batches.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task FrontierContinuationKeepsLaterOriginsWithSmallerOriginalIds(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var host = database.CreateContext<ContinuationContext>(options => new ContinuationContext(options));
        await host.Database.EnsureCreatedAsync(cancellationToken);
        await host.Database.OpenConnectionAsync(cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        await GraphAdjacencyReadRegressionScenario.PrepareContinuationAsync(host, adjacency: true, cancellationToken);
        var graph = host
            .Graph<GraphScalabilityAccess>()
            .InGraph(1L)
            .Structural();

        // Act
        var pairs = await graph
            .ConnectionsFrom(node => node.Key == 1L || node.Key == 2L)
            .ToListAsync(cancellationToken);

        // Assert
        GraphAdjacencyReadRegressionScenario.AssertContinuation(pairs);
        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.Empty(host.ChangeTracker.Entries());
    }

    /// <summary>A matching named arc never replaces the selected original's authoritative participation.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task DirectArcKeyCorrelationRetainsTheCompleteOriginalOwnerWitness(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var host = database.CreateContext<OwnerContext>(options => new OwnerContext(options));
        await host.Database.EnsureCreatedAsync(cancellationToken);
        await host.Database.OpenConnectionAsync(cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        var before = await GraphAdjacencyReadRegressionScenario.PrepareAsync(host, cancellationToken);

        // Act
        var result = await GraphAdjacencyReadRegressionScenario.CorruptAndReadAsync(host, cancellationToken);

        // Assert
        Assert.Equal(s_expectedProviderAdjacencyReadRegression1, before);
        Assert.Equal(1, result.Changed);
        Assert.Equal(0, result.AfterCount);
        Assert.False(result.IsValid);
        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.Empty(host.ChangeTracker.Entries());
    }

    private sealed class OwnerContext : DbContext
    {
        public OwnerContext(
            DbContextOptions<OwnerContext> options
        )
            : base(options) { }

        protected override void OnModelCreating(
            ModelBuilder model
        ) => GraphAdjacencyReadRegressionScenario.Configure(model);
    }

    private sealed class ContinuationContext : DbContext
    {
        public ContinuationContext(
            DbContextOptions<ContinuationContext> options
        )
            : base(options) { }

        protected override void OnModelCreating(
            ModelBuilder model
        ) => GraphScalabilityWorkload.Configure(model, adjacency: true);
    }
}
