namespace Doka.Graph.Providers.Tests;

/// <summary>Checks native rollback relations independently of input size and the forward cancellation clock.</summary>
public sealed class ProviderDatabaseBeforeImageTests
{
    private const int EdgeCount = 128;
    private const int RetainedLimit = 64;
    private readonly ProviderDatabaseFixture _fixture;

    public ProviderDatabaseBeforeImageTests(
        ProviderDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>
    /// Preserves a large original relation under a smaller retained-state ceiling after a late failure.
    /// </summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task LargeFailedGroupRestoresPrefixWithoutRetainingEachChangedRow(
        string target
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, token, initializeSchema: false);
        await SeedAsync(database, token);
        await using var host = CreateContext(database, limited: true);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            token);

        await host
            .Prefixes
            .Where(row => row.Id == 1)
            .ExecuteUpdateAsync(
                update => update
                    .SetProperty(row => row.Value, "outer-prefix"),
                token);

        var writer = host
            .Graph<ImageGraph>()
            .InGraph(1L)
            .Structural()
            .Mutations();

        var primary = new InvalidOperationException("late-group-failure");
        var removed = 0;

        // Act
        var failure = await Record.ExceptionAsync(() => writer.ExecuteAsync(
            async (group, ct) =>
            {
                for (var index = 0; index < EdgeCount; index++)
                {
                    var receipt = await group
                        .Edge(index + 1L)
                        .RemoveAsync(ct);

                    removed += receipt.Outcome is GraphRemoveOutcome.Removed
                        ? 1
                        : 0;
                }

                throw primary;
            },
            token));

        var retained = await host
            .Edges
            .AsNoTracking()
            .OrderBy(row => row.Id)
            .Select(row => row.Id)
            .ToArrayAsync(token);

        var prefix = await host
            .Prefixes
            .Where(row => row.Id == 1)
            .Select(row => row.Value)
            .SingleAsync(token);

        var privateTables = await CountPrivateTablesAsync(host, database.Target, token);
        var info = failure is null
            ? null
            : GraphFailures.Inspect(failure);

        // Assert
        Assert.Same(primary, failure);
        Assert.Equal(EdgeCount, removed);
        Assert.True(EdgeCount > RetainedLimit);
        Assert.Equal(
            Enumerable
                .Range(1, EdgeCount)
                .Select(index => (long)index),
            retained);

        Assert.Equal("outer-prefix", prefix);
        Assert.Equal(0L, privateTables);
        Assert.NotNull(info);
        Assert.Equal(GraphRollbackDisposition.ScopeRolledBackHostUsable, info.Disposition);
        Assert.Empty(info.CleanupFailures);
        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.Empty(host.ChangeTracker.Entries());
    }

    /// <summary>Rolls back actual dispatched children and cleans native temporary storage after cancellation.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task CanceledGroupReconcilesAndCleansImagesWithoutUsingCanceledForwardWork(
        string target
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, token, initializeSchema: false);
        await SeedAsync(database, token);
        await using var host = CreateContext(database, limited: true);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            token);

        using var canceled = CancellationTokenSource.CreateLinkedTokenSource(token);
        var writer = host
            .Graph<ImageGraph>()
            .InGraph(1L)
            .Structural()
            .Mutations();

        var removed = 0;

        // Act
        var failure = await Record.ExceptionAsync(() => writer.ExecuteAsync(
            async (group, ct) =>
            {
                for (var index = 0; index < 4; index++)
                {
                    var receipt = await group
                        .Edge(index + 1L)
                        .RemoveAsync(ct);

                    removed += receipt.Outcome is GraphRemoveOutcome.Removed
                        ? 1
                        : 0;
                }

                canceled.Cancel();
                ct.ThrowIfCancellationRequested();
            },
            canceled.Token));

        var retained = await host.Edges.LongCountAsync(token);
        var privateTables = await CountPrivateTablesAsync(host, database.Target, token);
        var info = failure is null
            ? null
            : GraphFailures.Inspect(failure);

        // Assert
        Assert.Equal(
            canceled.Token,
            Assert.IsAssignableFrom<OperationCanceledException>(failure)
                .CancellationToken);

        Assert.Equal(4, removed);
        Assert.Equal(EdgeCount, retained);
        Assert.Equal(0L, privateTables);
        Assert.NotNull(info);
        Assert.Equal(GraphRollbackDisposition.ScopeRolledBackHostUsable, info.Disposition);
        Assert.Empty(info.CleanupFailures);
        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.Empty(host.ChangeTracker.Entries());
    }

    /// <summary>Removes private image relations before a successful receipt is returned.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task SuccessfulGroupReleasesAllNativeBeforeImageResources(
        string target
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, token, initializeSchema: false);
        await SeedAsync(database, token);
        await using var host = CreateContext(database, limited: true);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            token);

        var writer = host
            .Graph<ImageGraph>()
            .InGraph(1L)
            .Structural()
            .Mutations();

        // Act
        var receipt = await writer.ExecuteAsync(
            async (group, ct) =>
            {
                await group
                    .Edge(1L)
                    .RemoveAsync(ct);
            },
            token);

        var retained = await host.Edges.LongCountAsync(token);
        var privateTables = await CountPrivateTablesAsync(host, database.Target, token);

        // Assert
        Assert.Equal(1L, receipt.CompletedOperationCount);
        Assert.Equal(EdgeCount - 1L, retained);
        Assert.Equal(0L, privateTables);
        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.Empty(host.ChangeTracker.Entries());
    }

    private static ImageContext CreateContext(
        ProviderDatabase database,
        bool limited
    ) =>
        database.CreateContext<ImageContext>(
            options => new ImageContext(options),
            limited
                ? options => options.QueryLimits(new GraphQueryOptions { MaxRetainedSearchStates = RetainedLimit })
                : null);

    private static async Task SeedAsync(
        ProviderDatabase database,
        CancellationToken token
    )
    {
        await using var seed = CreateContext(database, limited: false);
        await seed.Database.EnsureCreatedAsync(token);
        await using var transaction = await seed.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            token);

        seed.Nodes.AddRange(new ImageNode { Id = 1 }, new ImageNode { Id = 2 });
        seed.Prefixes.Add(
            new ImagePrefix
            {
                Id = 1,
                Value = "initial",
            });

        for (var index = 0; index < EdgeCount; index++)
        {
            seed.Edges.Add(
                new ImageEdge
                {
                    Id = index + 1,
                    Source = 1,
                    Target = 2,
                });
        }

        await seed.SaveGraphHostChangesAsync(seed.SaveChangesAsync, token);
        await transaction.CommitAsync(token);
    }

    private static async Task<long> CountPrivateTablesAsync(
        DbContext context,
        ProviderTarget target,
        CancellationToken token
    )
    {
        await using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        var transaction = context.Database.CurrentTransaction
            ?? throw new InvalidOperationException(
                "The temporary-storage oracle requires its original Host transaction.");

        command.Transaction = transaction.GetDbTransaction();
        command.CommandText = target.IsSqlite
            ? "SELECT COUNT(*) FROM sqlite_temp_master WHERE type = 'table' AND "
            + "(name GLOB 'dg_before_*' OR name GLOB 'dg_current_*' OR name GLOB 'dg_owners_*')"
            : target.IsPostgres
                ? "SELECT COUNT(*) FROM pg_catalog.pg_class WHERE relnamespace = pg_my_temp_schema() AND "
                + "(relname LIKE 'dg_before_%' OR relname LIKE 'dg_current_%' OR relname LIKE 'dg_owners_%')"
                : "SELECT COUNT_BIG(*) FROM tempdb.sys.tables WHERE "
                + "(name LIKE '#dg[_]before[_]%' OR name LIKE '#dg[_]current[_]%' "
                + "OR name LIKE '#dg[_]owners[_]%') AND CHARINDEX('___', name) > 0 "
                + "AND object_id = OBJECT_ID(N'tempdb..' + LEFT(name, CHARINDEX('___', name) - 1))";

        var count = await command.ExecuteScalarAsync(token);

        return Convert.ToInt64(count, CultureInfo.InvariantCulture);
    }

    private sealed class ImageContext : DbContext
    {
        public ImageContext(
            DbContextOptions<ImageContext> options
        )
            : base(options) { }

        internal DbSet<ImageNode> Nodes => Set<ImageNode>();
        internal DbSet<ImageEdge> Edges => Set<ImageEdge>();
        internal DbSet<ImagePrefix> Prefixes => Set<ImagePrefix>();

        protected override void OnModelCreating(
            ModelBuilder model
        )
        {
            var nodes = model.Entity<ImageNode>();
            nodes
                .ToTable("ImageNodes")
                .HasKey(row => row.Id);

            nodes
                .Property(row => row.Id)
                .ValueGeneratedNever();

            var edges = model.Entity<ImageEdge>();
            edges
                .ToTable("ImageEdges")
                .HasKey(row => row.Id);

            edges
                .Property(row => row.Id)
                .ValueGeneratedNever();

            var prefixes = model.Entity<ImagePrefix>();
            prefixes
                .ToTable("ImagePrefixes")
                .HasKey(row => row.Id);

            prefixes
                .Property(row => row.Id)
                .ValueGeneratedNever();

            prefixes
                .Property(row => row.Value)
                .HasMaxLength(64);

            model.HasGraph<ImageGraph>(graph =>
            {
                graph
                    .HasIdentity("providers.database-images")
                    .FixedInstance(1L)
                    .IsDirected()
                    .IsMultigraph();

                graph.Nodes<ImageNode>(node => node.HasNodeKey(row => row.Id));
                graph.Edges<ImageEdge>(edge => edge
                    .HasEdgeKey(row => row.Id)
                    .HasSource(row => row.Source)
                    .HasTarget(row => row.Target));
            });
        }
    }

    private sealed class ImageGraph : GraphAccess<long, long, long> { }

    private sealed class ImageNode
    {
        public long Id { get; set; }
    }

    private sealed class ImageEdge
    {
        public long Id { get; set; }
        public long Source { get; set; }
        public long Target { get; set; }
    }

    private sealed class ImagePrefix
    {
        public long Id { get; set; }
        public string Value { get; set; } = string.Empty;
    }
}
