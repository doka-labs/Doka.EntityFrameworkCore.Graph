using Doka.Graph.Testing;

namespace Doka.Graph.Providers.Tests;

/// <summary>Qualifies exact native set population and detailed corruption fallback on portable engines.</summary>
public sealed class ProviderSetPopulationTests
{
    private readonly ProviderDatabaseFixture _fixture;

    public ProviderSetPopulationTests(
        ProviderDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Runs each corrupt role against every selected native primary provider.</summary>
    public static TheoryData<string, bool> Cases
    {
        get
        {
            var cases = new TheoryData<string, bool>();

            foreach (var target in ProviderTarget.Selected())
            {
                cases.Add(target.Alias, true);
                cases.Add(target.Alias, false);
            }

            return cases;
        }
    }

    /// <summary>Neither a missing arc nor a valid-FK wrong endpoint can receive clean coverage.</summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task SetPopulationDetectsAndRepairsMissingOrWrongEndpointRows(
        string target,
        bool missing
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, token, initializeSchema: false);
        await using var host = database.CreateContext<PopulationContext>(options => new PopulationContext(options));
        await host.Database.EnsureCreatedAsync(token);
        await host.Database.OpenConnectionAsync(token);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            token);

        await GraphPopulationRegressionScenario.PrepareAsync(host, token);
        await GraphPopulationRegressionScenario.CorruptAsync(host, missing, token);

        // Act
        var result = await GraphPopulationRegressionScenario.RepairAsync(host, token);

        // Assert
        Assert.False(result.BeforeValid);
        Assert.True(result.AfterValid);
        Assert.Equal(2, result.Hops);
        Assert.Equal(2L, result.Originals);
        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.Empty(host.ChangeTracker.Entries());
    }

    /// <summary>A complete set rebuild is still owned by the Host transaction and rolls back with it.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task HostRollbackRestoresThePreviousSetGenerationAndAllPublicResults(
        string target
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, token, initializeSchema: false);
        await using var host = database.CreateContext<PopulationContext>(options => new PopulationContext(options));
        await host.Database.EnsureCreatedAsync(token);
        await host.Database.OpenConnectionAsync(token);
        await using (var initial = await host.Database.BeginTransactionAsync(ProviderTarget.MutationIsolation, token))
        {
            await GraphPopulationRegressionScenario.PrepareAsync(host, token);
            await initial.CommitAsync(token);
        }

        var before = await GraphPopulationRegressionScenario.ActiveAsync(host, token);
        var graph = host
            .Graph<GraphScalabilityAccess>()
            .InGraph(1L)
            .Structural();

        // Act
        ulong replacement;

        await using (var mutation = await host.Database.BeginTransactionAsync(ProviderTarget.MutationIsolation, token))
        {
            await graph
                .Maintenance()
                .RebuildAsync(token);

            replacement = await GraphPopulationRegressionScenario.ActiveAsync(host, token);
            await mutation.RollbackAsync(token);
        }

        var restored = await GraphPopulationRegressionScenario.ActiveAsync(host, token);
        await using var check = await host.Database.BeginTransactionAsync(ProviderTarget.MutationIsolation, token);
        var report = await graph
            .Maintenance()
            .ValidateAsync(token);

        var path = await graph
            .PathsBetween(1L, 3L)
            .ShortestAsync(token);

        // Assert
        Assert.True(replacement > before);
        Assert.Equal(before, restored);
        Assert.True(report.IsValid);
        Assert.Equal(2, path.Path?.Count);
        Assert.Empty(host.ChangeTracker.Entries());
    }

    /// <summary>An incomplete EF root discriminator remains a real source participation predicate.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task IncompleteRootDiscriminatorCannotAdmitAnUnmappedPhysicalEndpoint(
        string target
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, token, initializeSchema: false);
        await using var host = database.CreateContext<IncompleteContext>(options => new IncompleteContext(options));
        await host.Database.EnsureCreatedAsync(token);
        await host.Database.OpenConnectionAsync(token);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            token);

        await GraphPopulationRegressionScenario.PrepareIncompleteRootAsync(host, token);
        var graph = host
            .Graph<GraphScalabilityAccess>()
            .InGraph(1L)
            .Structural();

        // Act
        var report = await graph
            .Maintenance()
            .ValidateAsync(
                new GraphValidationOptions
                {
                    Areas = GraphValidationAreas.Structure,
                },
                token);

        var participating = await host
            .Set<GraphScaleNode>()
            .LongCountAsync(token);

        // Assert
        Assert.False(report.IsValid);
        Assert.Equal(2L, participating);
        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.Empty(host.ChangeTracker.Entries());
    }

    private sealed class PopulationContext : DbContext
    {
        public PopulationContext(
            DbContextOptions<PopulationContext> options
        )
            : base(options) { }

        protected override void OnModelCreating(
            ModelBuilder model
        ) =>
            GraphScalabilityWorkload.Configure(model, adjacency: true);
    }

    private sealed class IncompleteContext : DbContext
    {
        public IncompleteContext(
            DbContextOptions<IncompleteContext> options
        )
            : base(options) { }

        protected override void OnModelCreating(
            ModelBuilder model
        )
        {
            GraphScalabilityWorkload.Configure(model, adjacency: true);
            model
                .Entity<GraphScaleNode>()
                .HasDiscriminator<string>("NodeKind")
                .HasValue<GraphScaleNode>("included")
                .IsComplete(false);
        }
    }
}
