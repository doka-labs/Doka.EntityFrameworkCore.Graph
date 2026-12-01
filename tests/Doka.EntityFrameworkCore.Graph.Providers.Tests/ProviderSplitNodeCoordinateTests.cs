namespace Doka.Graph.Providers.Tests;

/// <summary>Qualifies a node key stored in every fragment of an entity split across two tables.</summary>
public sealed class ProviderSplitNodeCoordinateTests
{
    private readonly ProviderDatabaseFixture _fixture;

    public ProviderSplitNodeCoordinateTests(
        ProviderDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Selects the SQLite and PostgreSQL profiles, whose split key columns can drift independently.</summary>
    public static TheoryData<string> SplitTargets
    {
        get
        {
            var targets = new TheoryData<string>();
            var selected = ProviderTarget.Selected();

            // WHY: Scan the indexed target selection in order when choosing the available split-table cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < selected.Count; index++)
            {
                if (selected[index].IsSqlite
                    || selected[index].IsPostgres)
                {
                    targets.Add(selected[index].Alias);
                }
            }

            return targets;
        }
    }

    /// <summary>Key columns with one native domain in both fragments produce the reachable nodes.</summary>
    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(SplitTargets))]
    public async Task ReachableFrom_SplitKeyWithOneNativeDomain_FindsTheNodes(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var host = database.CreateContext<SplitContext>(options => new SplitContext(options));
        await host.Database.EnsureCreatedAsync(cancellationToken);
        await SeedAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        // Act
        var reached = await Scope(host)
            .ReachableFrom("a")
            .ToListAsync(cancellationToken);

        // Assert
        Assert.Equal(
            ["b", "c"],
            reached
                .Select(node => node.Key)
                .Order(StringComparer.Ordinal));
    }

    /// <summary>A second fragment whose key collation differs splits the equality domain and is rejected.</summary>
    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(SplitTargets))]
    public async Task ReachableFrom_SplitKeyCollationDrift_IsRejected(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var host = database.CreateContext<SplitContext>(options => new SplitContext(options));
        await CreateDriftedAsync(host, database.Target, cancellationToken);
        await SeedAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(() => Scope(host)
            .ReachableFrom("a")
            .ToListAsync(cancellationToken));

        // Assert
        var rejection = Assert.IsType<GraphQueryException>(failure);
        Assert.Equal(GraphQueryFailureReason.UnsupportedCombination, rejection.Reason);
        Assert.Contains("lossless equality domain", rejection.Message, StringComparison.Ordinal);
    }

    private static GraphScope<long, string, long> Scope(
        SplitContext host
    ) => host
        .Graph<SplitGraph>()
        .InGraph(1L)
        .Structural();

    // WHY: SQLite cannot alter a column collation in place, so the details fragment is created from EF's script with
    // one changed key column. PostgreSQL alters the details fragment's key column directly.
    private static async Task CreateDriftedAsync(
        SplitContext host,
        ProviderTarget target,
        CancellationToken cancellationToken
    )
    {
        if (target.IsSqlite)
        {
            var script = host.Database.GenerateCreateScript();
            var details = script.IndexOf("CREATE TABLE \"SplitNodeDetails\"", StringComparison.Ordinal);
            var drifted = script[..details]
                + script[details..]
                    .Replace(
                        "\"Code\" TEXT COLLATE NOCASE",
                        "\"Code\" TEXT",
                        StringComparison.Ordinal);

            Assert.NotEqual(script, drifted);

            await host.Database.OpenConnectionAsync(cancellationToken);
            await using var command = host
                .Database
                .GetDbConnection()
                .CreateCommand();

            command.CommandText = drifted;
            await command.ExecuteNonQueryAsync(cancellationToken);

            return;
        }

        await host.Database.EnsureCreatedAsync(cancellationToken);
        const string statement = """
            ALTER TABLE "SplitNodeDetails" ALTER COLUMN "Code" TYPE character varying(32) COLLATE "POSIX"
            """;

        await host.Database.ExecuteSqlRawAsync(statement, cancellationToken);
    }

    private static async Task SeedAsync(
        SplitContext host,
        CancellationToken cancellationToken
    )
    {
        host.Nodes.AddRange(
            new SplitNode
            {
                Code = "a",
                Name = "A",
                Label = "first",
            },
            new SplitNode
            {
                Code = "b",
                Name = "B",
                Label = "second",
            },
            new SplitNode
            {
                Code = "c",
                Name = "C",
                Label = "third",
            });

        host.Edges.AddRange(
            new SplitEdge
            {
                Id = 1,
                Source = "a",
                Target = "b",
            },
            new SplitEdge
            {
                Id = 2,
                Source = "b",
                Target = "c",
            });

        await ProviderExplicitKeys.SaveAsync<SplitEdge>(
            host,
            () => host.SaveChangesAsync(cancellationToken),
            cancellationToken);

        host.ChangeTracker.Clear();
    }

    private sealed class SplitContext : DbContext
    {
        public SplitContext(
            DbContextOptions<SplitContext> options
        )
            : base(options) { }

        internal DbSet<SplitNode> Nodes => Set<SplitNode>();
        internal DbSet<SplitEdge> Edges => Set<SplitEdge>();

        protected override void OnModelCreating(
            ModelBuilder model
        )
        {
            var nodes = model.Entity<SplitNode>();
            nodes
                .ToTable("SplitNodes")
                .SplitToTable("SplitNodeDetails", details => details.Property(row => row.Label))
                .HasKey(row => row.Code);

            nodes
                .Property(row => row.Code)
                .HasMaxLength(32)
                .UseCollation(IdentityNativeCollation.For(Database.ProviderName));

            var edges = model.Entity<SplitEdge>();
            edges
                .ToTable("SplitEdges")
                .HasKey(row => row.Id);

            edges
                .Property(row => row.Id)
                .ValueGeneratedNever();

            edges
                .Property(row => row.Source)
                .HasMaxLength(32)
                .UseCollation(IdentityNativeCollation.For(Database.ProviderName));

            edges
                .Property(row => row.Target)
                .HasMaxLength(32)
                .UseCollation(IdentityNativeCollation.For(Database.ProviderName));

            model.HasGraph<SplitGraph>(graph =>
            {
                graph
                    .HasIdentity("providers.split-node-coordinates")
                    .FixedInstance(1L)
                    .IsDirected()
                    .IsMultigraph();

                graph.Nodes<SplitNode>(node => node.HasNodeKey(row => row.Code));
                graph.Edges<SplitEdge>(edge => edge
                    .HasEdgeKey(row => row.Id)
                    .HasSource(row => row.Source)
                    .HasTarget(row => row.Target));
            });
        }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class SplitGraph : GraphAccess<long, string, long>;

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class SplitNode
    {
        public string Code { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string Label { get; set; } = string.Empty;
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class SplitEdge
    {
        public long Id { get; set; }
        public string Source { get; set; } = string.Empty;
        public string Target { get; set; } = string.Empty;
    }
}
