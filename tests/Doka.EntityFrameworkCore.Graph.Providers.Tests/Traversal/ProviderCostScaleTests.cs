namespace Doka.Graph.Providers.Tests;

/// <summary>Stores exact decimal costs or rejects values that a bounded native column would round.</summary>
public sealed class ProviderCostScaleTests
{
    private static readonly GraphCosts<decimal> s_fare = GraphCosts.Decimal("providers.scale-fare");

    private readonly ProviderDatabaseFixture _fixture;

    public ProviderCostScaleTests(
        ProviderDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Each selected profile, including SQL Server.</summary>
    public static TheoryData<string> Targets
    {
        get
        {
            var targets = new TheoryData<string>();

            foreach (var target in ProviderTarget.Selected())
            {
                targets.Add(target.Alias);
            }

            return targets;
        }
    }

    /// <summary>
    /// A value with more fractional digits than decimal(18,2) is rejected where the engine enforces the scale; SQLite
    /// ignores declared numeric facets and stores the exact value.
    /// </summary>
    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(Targets))]
    public async Task SetAsync_ValueBeyondColumnScale_IsRejectedOrStoredExactly(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var host = database.CreateContext<ScaleContext>(options => new ScaleContext(options));
        await SeedAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(() => Writer(host)
            .Edge(1L)
            .WithCosts(s_fare)
            .SetAsync(0.1234567890123456789m, cancellationToken));

        var stored = await StoredFareAsync(host, cancellationToken);

        // Assert
        if (database.Target.IsSqlite)
        {
            Assert.Null(failure);
            Assert.Equal(0.1234567890123456789m, stored);
        }
        else
        {
            Assert.IsType<GraphMutationRejectedException>(failure);
            Assert.Equal(1m, stored);
        }
    }

    /// <summary>
    /// A requested value that the stored rounded value only equals after rounding is never unchanged.
    /// </summary>
    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(Targets))]
    public async Task SetAsync_ValueRoundingToTheStoredValue_IsNotUnchanged(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var host = database.CreateContext<ScaleContext>(options => new ScaleContext(options));
        await SeedAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        var edge = Writer(host)
            .Edge(1L)
            .WithCosts(s_fare);

        await edge.SetAsync(0.12m, cancellationToken);

        // Act
        var outcome = await Record.ExceptionAsync(() => edge.SetAsync(0.1234567890123456789m, cancellationToken));
        var stored = await StoredFareAsync(host, cancellationToken);

        // Assert
        if (database.Target.IsSqlite)
        {
            Assert.Null(outcome);
            Assert.Equal(0.1234567890123456789m, stored);
        }
        else
        {
            Assert.IsType<GraphMutationRejectedException>(outcome);
            Assert.Equal(0.12m, stored);
        }
    }

    /// <summary>A value within the column's precision and scale is stored on every engine.</summary>
    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(Targets))]
    public async Task SetAsync_ValueWithinColumnScale_IsStored(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var host = database.CreateContext<ScaleContext>(options => new ScaleContext(options));
        await SeedAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        // Act
        var receipt = await Writer(host)
            .Edge(1L)
            .WithCosts(s_fare)
            .SetAsync(0.12m, cancellationToken);

        var stored = await StoredFareAsync(host, cancellationToken);

        // Assert
        Assert.Equal(GraphChangeOutcome.Changed, receipt.Outcome);
        Assert.Equal(0.12m, stored);
    }

    private static GraphMutationWriter<long, long, long> Writer(
        ScaleContext host
    ) => host
        .Graph<ScaleGraph>()
        .InGraph(1L)
        .Structural()
        .Mutations();

    private static async Task<decimal> StoredFareAsync(
        ScaleContext host,
        CancellationToken cancellationToken
    )
    {
        host.ChangeTracker.Clear();

        return await host
            .Edges
            .Where(row => row.Id == 1)
            .Select(row => row.Fare)
            .SingleAsync(cancellationToken);
    }

    private static async Task SeedAsync(
        ScaleContext host,
        CancellationToken cancellationToken
    )
    {
        await host.Database.EnsureCreatedAsync(cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        host.Nodes.AddRange(new ScaleNode { Id = 1 }, new ScaleNode { Id = 2 });
        host.Edges.Add(
            new ScaleEdge
            {
                Id = 1,
                Source = 1,
                Target = 2,
                Fare = 1m,
            });

        await ProviderExplicitKeys.SaveAsync<ScaleEdge>(
            host,
            () => host.SaveGraphHostChangesAsync(host.SaveChangesAsync, cancellationToken),
            cancellationToken);

        await transaction.CommitAsync(cancellationToken);
        host.ChangeTracker.Clear();
    }

    private sealed class ScaleContext : DbContext
    {
        public ScaleContext(
            DbContextOptions<ScaleContext> options
        ) : base(options) { }

        internal DbSet<ScaleNode> Nodes => Set<ScaleNode>();
        internal DbSet<ScaleEdge> Edges => Set<ScaleEdge>();

        protected override void OnModelCreating(
            ModelBuilder model
        )
        {
            var nodes = model.Entity<ScaleNode>();
            nodes
                .ToTable("ScaleNodes")
                .HasKey(row => row.Id);

            nodes
                .Property(row => row.Id)
                .ValueGeneratedNever();

            var edges = model.Entity<ScaleEdge>();
            edges
                .ToTable("ScaleEdges")
                .HasKey(row => row.Id);

            edges
                .Property(row => row.Id)
                .ValueGeneratedNever();

            edges
                .Property(row => row.Fare)
                .HasPrecision(18, 2);

            model.HasGraph<ScaleGraph>(graph =>
            {
                graph
                    .HasIdentity("providers.cost-scale")
                    .FixedInstance(1L)
                    .IsDirected()
                    .IsMultigraph();

                graph.Nodes<ScaleNode>(node => node.HasNodeKey(row => row.Id));
                graph.Edges<ScaleEdge>(edge => edge
                    .HasEdgeKey(row => row.Id)
                    .HasSource(row => row.Source)
                    .HasTarget(row => row.Target)
                    .Costs(
                        s_fare,
                        cost => cost
                            .Read(row => row.Fare)
                            .WriteTo(row => row.Fare)));
            });
        }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class ScaleGraph : GraphAccess<long, long, long>;

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class ScaleNode
    {
        public long Id { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class ScaleEdge
    {
        public long Id { get; set; }
        public long Source { get; set; }
        public long Target { get; set; }
        public decimal Fare { get; set; }
    }
}
