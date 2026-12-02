namespace Doka.Graph.Providers.Tests;

/// <summary>Checks native generated text transport across physical character domains and OUTPUT variables.</summary>
public sealed class ProviderGeneratedTextOutputTests
{
    private readonly ProviderDatabaseFixture _fixture;

    public ProviderGeneratedTextOutputTests(
        ProviderDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Compiles the declared native character domain through SQL Server's public migration pipeline.</summary>
    [Fact]
    public void GenerateCreateScript_OfflineSchemaPipeline_PreservesTheGeneratedPhysicalCharacterDomain()
    {
        // Arrange
        var options = new DbContextOptionsBuilder<GeneratedTextContext>().UseSqlServer(
                "Server=127.0.0.1;Database=unopened;User Id=unused;Password=unused;Encrypt=false",
                native => native.UseGraphs())
            .Options;

        using var host = new GeneratedTextContext(options);

        // Act
        var script = host.Database.GenerateCreateScript();
        var support = host
            .Graph<GeneratedTextGraph>()
            .InGraph(1L)
            .Structural()
            .Mutations()
            .InspectSupport(GraphMutationOperation.CreateEdge);

        // Assert
        Assert.Contains("varchar(64)", script, StringComparison.Ordinal);
        Assert.Contains("Cyrillic_General_100_BIN2", script, StringComparison.Ordinal);
        Assert.Contains("NCHAR(1046)", script, StringComparison.Ordinal);
        Assert.NotEqual(GraphSupportStatus.Unsupported, support.Status);
        Assert.Equal(
            ConnectionState.Closed,
            host.Database.GetDbConnection()
                .State);
    }

    /// <summary>
    /// Returns the actual non-ASCII generated key through a native column with an explicit character domain.
    /// </summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task CreateEdgeAsync_GeneratedTextKeys_RoundtripThroughThePhysicalColumnDomain(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var host = database.CreateContext<GeneratedTextContext>(options =>
            new GeneratedTextContext(options));

        await host.Database.EnsureCreatedAsync(cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        host.Nodes.AddRange(new GeneratedNode { Id = 1 }, new GeneratedNode { Id = 2 });
        await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, cancellationToken);
        host.ChangeTracker.Clear();
        var writer = host
            .Graph<GeneratedTextGraph>()
            .InGraph(1L)
            .Structural()
            .Mutations();

        // Act
        var created = await writer.CreateEdgeAsync(new EdgeInput<long>(1, 2), cancellationToken);
        var stored = await host
            .Edges
            .AsNoTracking()
            .Select(row => row.Id)
            .SingleAsync(cancellationToken);

        // Assert
        Assert.Equal("\u0416", created.Key);
        Assert.Equal("\u0416", stored);
        Assert.Equal(stored, created.Key);
        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.Empty(host.ChangeTracker.Entries());
    }

    private sealed class GeneratedTextContext : DbContext
    {
        public GeneratedTextContext(
            DbContextOptions<GeneratedTextContext> options
        )
            : base(options) { }

        internal DbSet<GeneratedNode> Nodes => Set<GeneratedNode>();
        internal DbSet<GeneratedTextEdge> Edges => Set<GeneratedTextEdge>();

        protected override void OnModelCreating(
            ModelBuilder model
        )
        {
            var nodes = model.Entity<GeneratedNode>();
            nodes
                .ToTable("GeneratedNodes")
                .HasKey(row => row.Id);

            nodes
                .Property(row => row.Id)
                .ValueGeneratedNever();

            var edges = model.Entity<GeneratedTextEdge>();
            edges
                .ToTable("GeneratedEdges")
                .HasKey(row => row.Id);

            var key = edges
                .Property(row => row.Id)
                .HasMaxLength(64)
                .IsUnicode(false)
                .ValueGeneratedOnAdd();

            if (Database.IsSqlServer())
            {
                // WHY: This physical varchar uses codepage 1251. A database-default codepage-1252
                // OUTPUT variable would replace its generated Cyrillic character before materialization, and SqlClient
                // encodes a varchar parameter in the database code page, so EF Core sends the key as nvarchar.
                key
                    .HasColumnType("varchar(64)")
                    .IsUnicode()
                    .UseCollation("Cyrillic_General_100_BIN2")
                    .HasDefaultValueSql(
                        "CONVERT(varchar(64), NCHAR(1046) COLLATE Cyrillic_General_100_BIN2)");
            }
            else if (Database.IsNpgsql())
            {
                key
                    .UseCollation("C")
                    .HasDefaultValueSql("chr(1046)");
            }
            else
            {
                key
                    .UseCollation("BINARY")
                    .HasDefaultValueSql("char(1046)");
            }

            model.HasGraph<GeneratedTextGraph>(graph =>
            {
                graph
                    .HasIdentity("providers.generated-text-output")
                    .FixedInstance(1L)
                    .IsDirected()
                    .IsMultigraph();

                graph.Nodes<GeneratedNode>(node => node.HasNodeKey(row => row.Id));
                graph.Edges<GeneratedTextEdge>(edge => edge
                    .HasEdgeKey(row => row.Id)
                    .HasSource(row => row.Source)
                    .HasTarget(row => row.Target));
            });
        }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class GeneratedTextGraph : GraphAccess<long, long, string>;

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class GeneratedNode
    {
        public long Id { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class GeneratedTextEdge
    {
        public string Id { get; set; } = string.Empty;
        public long Source { get; set; }
        public long Target { get; set; }
    }
}
