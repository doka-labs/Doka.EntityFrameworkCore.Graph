namespace Doka.Graph.Providers.Tests;

/// <summary>Requires each consumed PostgreSQL source to resolve to one permanent base table.</summary>
public sealed class ProviderPostgresCatalogTests
{
    private readonly ProviderDatabaseFixture _fixture;

    public ProviderPostgresCatalogTests(
        ProviderDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Selects only actual PostgreSQL profiles.</summary>
    public static TheoryData<string> PostgresTargets => ProviderPostgresWriterTransactionTests.PostgresTargets;

    /// <summary>Each selected PostgreSQL profile with each relation that is no permanent base table.</summary>
    public static TheoryData<string, string> DriftCases
    {
        get
        {
            var cases = new TheoryData<string, string>();

            foreach (var target in PostgresTargets)
            {
                cases.Add(target.Data, "temp-shadow");
                cases.Add(target.Data, "view");
                cases.Add(target.Data, "missing");
            }

            return cases;
        }
    }

    /// <summary>Permanent base tables on the search path qualify the read view.</summary>
    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(PostgresTargets))]
    public async Task ShortestAsync_PermanentBaseTables_AreQualified(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await ProviderSeed.InitializeAsync(host, cancellationToken, ProviderSeed.Edge(11, 1, 4));
        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        // Act
        var path = await ProviderSeed
            .Scope(host)
            .PathsBetween(1, 4)
            .ShortestAsync(cancellationToken);

        // Assert
        Assert.NotNull(path);
    }

    /// <summary>A temporary shadow, a view or a missing relation under the edge table name is rejected.</summary>
    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(DriftCases))]
    public async Task ShortestAsync_EdgeRelationIsNoPermanentBaseTable_IsRejected(
        string target,
        string drift
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await ProviderSeed.InitializeAsync(host, cancellationToken, ProviderSeed.Edge(11, 1, 4));
        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        var table = host.Model.FindEntityType(typeof(ProviderEdge))!.GetTableName()!;
        var quoted = host
            .GetService<ISqlGenerationHelper>()
            .DelimitIdentifier(table);

        var moved = host
            .GetService<ISqlGenerationHelper>()
            .DelimitIdentifier(table + "Moved");

        var statements = drift switch
        {
            "temp-shadow" => $$"""CREATE TEMP TABLE {{quoted}} ("Id" bigint)""",
            "view" => $$"""
                ALTER TABLE {{quoted}} RENAME TO {{moved}};
                CREATE VIEW {{quoted}} AS SELECT * FROM {{moved}}
                """,
            _ => $$"""ALTER TABLE {{quoted}} RENAME TO {{moved}}""",
        };

        await host.Database.ExecuteSqlRawAsync(statements, cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(() => ProviderSeed
            .Scope(host)
            .PathsBetween(1, 4)
            .ShortestAsync(cancellationToken));

        // Assert
        var rejection = Assert.IsType<GraphQueryException>(failure);
        Assert.Equal(GraphQueryFailureReason.UnsupportedCombination, rejection.Reason);
        Assert.Contains("permanent base or partitioned table", rejection.Message, StringComparison.Ordinal);
    }

    /// <summary>Schema-qualified permanent tables resolve through their own schema, not the search path.</summary>
    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(PostgresTargets))]
    public async Task ShortestAsync_SchemaQualifiedTables_AreQualified(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var host = database.CreateContext<SchemaContext>(options => new SchemaContext(options));
        await host.Database.EnsureCreatedAsync(cancellationToken);
        host.Nodes.AddRange(new SchemaNode { Id = 1 }, new SchemaNode { Id = 2 });
        host.Edges.Add(
            new SchemaEdge
            {
                Id = 1,
                Source = 1,
                Target = 2,
            });

        await host.SaveChangesAsync(cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        // Act
        var path = await host
            .Graph<SchemaGraph>()
            .InGraph(1L)
            .Structural()
            .PathsBetween(1, 2)
            .ShortestAsync(cancellationToken);

        // Assert
        Assert.NotNull(path);
    }

    private sealed class SchemaContext : DbContext
    {
        public SchemaContext(
            DbContextOptions<SchemaContext> options
        )
            : base(options) { }

        internal DbSet<SchemaNode> Nodes => Set<SchemaNode>();
        internal DbSet<SchemaEdge> Edges => Set<SchemaEdge>();

        protected override void OnModelCreating(
            ModelBuilder model
        )
        {
            model.HasDefaultSchema("graph_source");

            var nodes = model.Entity<SchemaNode>();
            nodes
                .ToTable("SchemaNodes")
                .HasKey(row => row.Id);

            nodes
                .Property(row => row.Id)
                .ValueGeneratedNever();

            var edges = model.Entity<SchemaEdge>();
            edges
                .ToTable("SchemaEdges")
                .HasKey(row => row.Id);

            edges
                .Property(row => row.Id)
                .ValueGeneratedNever();

            model.HasGraph<SchemaGraph>(graph =>
            {
                graph
                    .HasIdentity("providers.postgres-catalog-schema")
                    .FixedInstance(1L)
                    .IsDirected()
                    .IsMultigraph();

                graph.Nodes<SchemaNode>(node => node.HasNodeKey(row => row.Id));
                graph.Edges<SchemaEdge>(edge => edge
                    .HasEdgeKey(row => row.Id)
                    .HasSource(row => row.Source)
                    .HasTarget(row => row.Target));
            });
        }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class SchemaGraph : GraphAccess<long, long, long>;

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class SchemaNode
    {
        public long Id { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class SchemaEdge
    {
        public long Id { get; set; }
        public long Source { get; set; }
        public long Target { get; set; }
    }
}
