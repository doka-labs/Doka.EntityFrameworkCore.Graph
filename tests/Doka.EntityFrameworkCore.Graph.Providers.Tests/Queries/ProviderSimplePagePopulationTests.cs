namespace Doka.Graph.Providers.Tests;

/// <summary>Exercises the directed simple layout with an incomplete page and actual text witnesses.</summary>
public sealed class ProviderSimplePagePopulationTests
{
    private const string ObservePageArcStatementsSql = """
        CREATE TABLE page_operations (operation text NOT NULL);
        CREATE FUNCTION observe_page() RETURNS trigger LANGUAGE plpgsql AS $$
        BEGIN
            INSERT INTO page_operations SELECT TG_OP || COUNT(*) FROM affected;
            RETURN NULL;
        END;
        $$;
        CREATE TRIGGER observe_insert AFTER INSERT ON "PageAdjSimpleArc"
            REFERENCING NEW TABLE AS affected
            FOR EACH STATEMENT EXECUTE FUNCTION observe_page();
        CREATE TRIGGER observe_delete AFTER DELETE ON "PageAdjSimpleArc"
            REFERENCING OLD TABLE AS affected
            FOR EACH STATEMENT EXECUTE FUNCTION observe_page();
        """;

    private readonly ProviderDatabaseFixture _fixture;

    public ProviderSimplePagePopulationTests(
        ProviderDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task RebuildOnlineAsync_SimpleTextKeys_CopiesTwoPagesAndPreservesWitnesses(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var host = database.CreateContext<PageContext>(options => new PageContext(options));
        await host.Database.EnsureCreatedAsync(cancellationToken);
        await host.Database.OpenConnectionAsync(cancellationToken);
        var graph = host
            .Graph<PageGraph>()
            .InGraph(1L)
            .Structural();

        await using (var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken))
        {
            host.Add(new GraphScaleInstance { Id = 1 });
            await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, cancellationToken);
            await SeedAsync(host, cancellationToken);
            await graph
                .Maintenance()
                .RebuildAsync(cancellationToken);

            await transaction.CommitAsync(cancellationToken);
        }

        if (database.Target.IsPostgres)
        {
            // WHY: A native statement trigger counts actual DML, including direct ADO.NET commands outside EF.
            await host.Database.ExecuteSqlRawAsync(ObservePageArcStatementsSql, cancellationToken);
        }

        var retainedRows = database.Target.IsPostgres
            ? await host
                .Database
                .SqlQueryRaw<long>("SELECT COUNT(*) FROM \"PageAdjSimpleArc\" GROUP BY \"Generation\"")
                .ToArrayAsync(cancellationToken)
            : [];

        var builds = 0;

        // Act
        var result = await graph
            .Maintenance()
            .RebuildOnlineAsync(
                async (phase, phaseCancellationToken) =>
                {
                    await using var writer = database.CreateContext<PageContext>(options => new PageContext(options));
                    await using var transaction = await writer.Database.BeginTransactionAsync(
                        phase.RequiredIsolation,
                        phaseCancellationToken);

                    await phase.ExecuteAsync(
                        writer
                            .Graph<PageGraph>()
                            .InGraph(1L)
                            .Structural(),
                        phaseCancellationToken);

                    await transaction.CommitAsync(phaseCancellationToken);

                    if (phase.Kind is GraphRebuildPhaseKind.Build)
                    {
                        builds++;
                    }
                },
                cancellationToken);

        var edgesAfterRebuild = await host
            .Set<PageEdge>()
            .CountAsync(cancellationToken);

        var operations = database.Target.IsPostgres
            ? await host
                .Database
                .SqlQueryRaw<string>("SELECT operation FROM page_operations ORDER BY operation")
                .ToArrayAsync(cancellationToken)
            : [];

        // Assert
        Assert.Equal(GraphRebuildMode.Online, result.Mode);
        Assert.Equal(2, builds);
        Assert.Equal(65, edgesAfterRebuild);

        if (database.Target.IsPostgres)
        {
            // WHY: Initial publication and the paused rebuild each retain 65 arcs. In the second cleanup
            // phase one arc and its generation consume two of 64 slots, leaving 62 for the next generation.
            Assert.Equal([65L, 65L], retainedRows);
            Assert.Equal("DELETE1,DELETE3,DELETE62,DELETE64,INSERT1,INSERT64", string.Join(",", operations));
        }
    }

    /// <summary>Seeds only the authoritative tables before the initial rebuild owns any adjacency.</summary>
    private static async Task SeedAsync(
        PageContext host,
        CancellationToken cancellationToken
    )
    {
        // WHY: One parameterized seed batch keeps host publication out of the measured rebuild workload.
        var values = new object[65];
        var placeholders = new string[values.Length];

        for (var index = 0; index < values.Length; index++)
        {
            values[index] = index.ToString(CultureInfo.InvariantCulture);
            placeholders[index] = $"(1, {{{index}}})";
        }

        var insert = $$"""
            INSERT INTO "PageNodes" ("GraphId", "Key") VALUES (1, 'root'), {{string.Join(", ", placeholders)}}
            """;

        await host.Database.ExecuteSqlRawAsync(insert, values, cancellationToken);
        await host.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO "PageEdges" ("GraphId", "Source", "Target")
            SELECT "GraphId", 'root', "Key" FROM "PageNodes" WHERE "Key" <> 'root'
            """,
            cancellationToken);
    }

    private sealed class PageContext : DbContext
    {
        public PageContext(
            DbContextOptions<PageContext> options
        ) : base(options) { }

        protected override void OnModelCreating(
            ModelBuilder model
        )
        {
            model
                .Entity<GraphScaleInstance>()
                .HasKey(row => row.Id);

            model
                .Entity<GraphScaleInstance>()
                .Property(row => row.Id)
                .ValueGeneratedNever();

            model
                .Entity<PageNode>()
                .ToTable("PageNodes")
                .HasKey(row => new
                {
                    row.GraphId,
                    row.Key,
                });

            model
                .Entity<PageNode>()
                .Property(row => row.Key)
                .HasMaxLength(32);

            model
                .Entity<PageEdge>()
                .ToTable("PageEdges")
                .HasKey(row => new
                {
                    row.GraphId,
                    row.Source,
                    row.Target,
                });

            model
                .Entity<PageEdge>()
                .Property(row => row.Source)
                .HasMaxLength(32);

            model
                .Entity<PageEdge>()
                .Property(row => row.Target)
                .HasMaxLength(32);

            model.HasGraph<PageGraph>(graph =>
            {
                graph
                    .HasIdentity("page.simple")
                    .IsDirected();

                graph.Instances<GraphScaleInstance>(source => source.HasGraphKey(row => row.Id));
                graph.Nodes<PageNode>(source => source
                    .HasGraphKey(row => row.GraphId)
                    .HasNodeKey(row => row.Key));

                graph.Edges<PageEdge>(source => source
                    .HasGraphKey(row => row.GraphId)
                    .HasSource(row => row.Source)
                    .HasTarget(row => row.Target));

                graph.Adjacency(storage => storage
                    .ToTables("PageAdj")
                    .EnableOnlineRebuild());
            });
        }
    }

    private sealed class PageGraph : GraphAccess<long, string>;

    private sealed class PageNode
    {
        public long GraphId { get; init; } = 1;
        public string Key { get; init; } = "";
    }

    private sealed class PageEdge
    {
        public long GraphId { get; init; } = 1;
        public string Source { get; init; } = "root";
        public string Target { get; init; } = "";
    }
}
