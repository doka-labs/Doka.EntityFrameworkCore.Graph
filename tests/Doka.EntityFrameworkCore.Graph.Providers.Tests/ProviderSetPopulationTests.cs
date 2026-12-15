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

            var targets = ProviderTarget.Selected();

            // WHY: Keep the selected IReadOnlyList indexed while expanding its targets into theory cases in selection
            // order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                var target = targets[index];

                cases.Add(target.Alias, true);
                cases.Add(target.Alias, false);
            }

            return cases;
        }
    }

    /// <summary>Neither a missing arc nor a valid-FK wrong endpoint can receive clean coverage.</summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task RepairAsync_SetPopulation_DetectsAndRepairsMissingOrWrongEndpointRows(
        string target,
        bool missing
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var host = database.CreateContext<PopulationContext>(options => new PopulationContext(options));
        await host.Database.EnsureCreatedAsync(cancellationToken);
        await host.Database.OpenConnectionAsync(cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        await GraphPopulationRegressionScenario.PrepareAsync(host, cancellationToken);
        await GraphPopulationRegressionScenario.CorruptAsync(host, missing, cancellationToken);

        // Act
        var result = await GraphPopulationRegressionScenario.RepairAsync(host, cancellationToken);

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
    public async Task BeginTransactionAsync_HostRollback_RestoresThePreviousSetGenerationAndAllPublicResults(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var host = database.CreateContext<PopulationContext>(options => new PopulationContext(options));
        await host.Database.EnsureCreatedAsync(cancellationToken);
        await host.Database.OpenConnectionAsync(cancellationToken);
        await using (var initial = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken))
        {
            await GraphPopulationRegressionScenario.PrepareAsync(host, cancellationToken);
            await initial.CommitAsync(cancellationToken);
        }

        var before = await GraphPopulationRegressionScenario.ActiveAsync(host, cancellationToken);
        var graph = host
            .Graph<GraphScalabilityAccess>()
            .InGraph(1L)
            .Structural();

        // Act
        ulong replacement;

        await using (var mutation = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken))
        {
            await graph
                .Maintenance()
                .RebuildAsync(cancellationToken);

            replacement = await GraphPopulationRegressionScenario.ActiveAsync(host, cancellationToken);
            await mutation.RollbackAsync(cancellationToken);
        }

        var restored = await GraphPopulationRegressionScenario.ActiveAsync(host, cancellationToken);
        await using var check = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        var report = await graph
            .Maintenance()
            .ValidateAsync(cancellationToken);

        var path = await graph
            .PathsBetween(1L, 3L)
            .ShortestAsync(cancellationToken);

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
    public async Task ValidateAsync_IncompleteRootDiscriminator_CannotAdmitAnUnmappedPhysicalEndpoint(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var host = database.CreateContext<IncompleteContext>(options => new IncompleteContext(options));
        await host.Database.EnsureCreatedAsync(cancellationToken);
        await host.Database.OpenConnectionAsync(cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        await GraphPopulationRegressionScenario.PrepareIncompleteRootAsync(host, cancellationToken);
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
                cancellationToken);

        var participating = await host
            .Set<GraphScaleNode>()
            .LongCountAsync(cancellationToken);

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
        ) : base(options) { }

        protected override void OnModelCreating(
            ModelBuilder model
        ) => GraphScalabilityWorkload.Configure(model, adjacency: true);
    }

    private sealed class IncompleteContext : DbContext
    {
        public IncompleteContext(
            DbContextOptions<IncompleteContext> options
        ) : base(options) { }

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
