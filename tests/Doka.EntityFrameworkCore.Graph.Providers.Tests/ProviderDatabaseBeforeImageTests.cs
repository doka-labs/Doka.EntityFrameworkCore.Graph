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
    public async Task ExecuteAsync_LargeFailedGroup_RestoresPrefixWithoutRetainingEachChangedRow(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await SeedAsync(database, cancellationToken);
        await using var host = CreateContext(database, limited: true);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        await host
            .Prefixes
            .Where(row => row.Id == 1)
            .ExecuteUpdateAsync(
                update => update
                    .SetProperty(row => row.Value, "outer-prefix"),
                cancellationToken);

        var writer = host
            .Graph<ImageGraph>()
            .InGraph(1L)
            .Structural()
            .Mutations();

        var primary = new InvalidOperationException("late-group-failure");
        var removed = 0;

        // Act
        var failure = await Record.ExceptionAsync(() => writer.ExecuteAsync(
            async (group, callbackCancellationToken) =>
            {
                for (var index = 0; index < EdgeCount; index++)
                {
                    var receipt = await group
                        .Edge(index + 1L)
                        .RemoveAsync(callbackCancellationToken);

                    removed += receipt.Outcome is GraphRemoveOutcome.Removed
                        ? 1
                        : 0;
                }

                throw primary;
            },
            cancellationToken));

        var retained = await host
            .Edges
            .AsNoTracking()
            .OrderBy(row => row.Id)
            .Select(row => row.Id)
            .ToArrayAsync(cancellationToken);

        var prefix = await host
            .Prefixes
            .Where(row => row.Id == 1)
            .Select(row => row.Value)
            .SingleAsync(cancellationToken);

        var privateTables = await CountPrivateTablesAsync(host, database.Target, cancellationToken);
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
    public async Task ExecuteAsync_CanceledGroup_ReconcilesAndCleansImagesWithoutUsingCanceledForwardWork(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await SeedAsync(database, cancellationToken);
        await using var host = CreateContext(database, limited: true);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        using var canceled = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var writer = host
            .Graph<ImageGraph>()
            .InGraph(1L)
            .Structural()
            .Mutations();

        var removed = 0;

        // Act
        var failure = await Record.ExceptionAsync(() => writer.ExecuteAsync(
            async (group, callbackCancellationToken) =>
            {
                for (var index = 0; index < 4; index++)
                {
                    var receipt = await group
                        .Edge(index + 1L)
                        .RemoveAsync(callbackCancellationToken);

                    removed += receipt.Outcome is GraphRemoveOutcome.Removed
                        ? 1
                        : 0;
                }

                // WHY: The awaited mutation group completes this cancellation callback before the token source is
                // disposed.
                // WHY: Inject cancellation inline at this controlled callback phase before the boundary or pending
                // read resumes.
                // ReSharper disable once AccessToDisposedClosure
                // ReSharper disable once MethodHasAsyncOverload
                canceled.Cancel();
                callbackCancellationToken.ThrowIfCancellationRequested();
            },
            canceled.Token));

        var retained = await host.Edges.LongCountAsync(cancellationToken);
        var privateTables = await CountPrivateTablesAsync(host, database.Target, cancellationToken);
        var info = failure is null
            ? null
            : GraphFailures.Inspect(failure);

        // Assert
        Assert.Equal(
            canceled.Token,
            Assert.IsType<OperationCanceledException>(failure, exactMatch: false)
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
    public async Task ExecuteAsync_SuccessfulGroup_ReleasesAllNativeBeforeImageResources(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await SeedAsync(database, cancellationToken);
        await using var host = CreateContext(database, limited: true);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        var writer = host
            .Graph<ImageGraph>()
            .InGraph(1L)
            .Structural()
            .Mutations();

        long protectedTables = 0;

        // Act
        var receipt = await writer.ExecuteAsync(
            async (group, callbackCancellationToken) =>
            {
                protectedTables = await CountPrivateTablesAsync(host, database.Target, callbackCancellationToken);

                await group
                    .Edge(1L)
                    .RemoveAsync(callbackCancellationToken);
            },
            cancellationToken);

        var retained = await host.Edges.LongCountAsync(cancellationToken);
        var privateTables = await CountPrivateTablesAsync(host, database.Target, cancellationToken);

        // Assert
        // WHY: Only the protected node and edge images belong on the success path.
        Assert.Equal(2L, protectedTables);
        Assert.Equal(1L, receipt.CompletedOperationCount);
        Assert.Equal(EdgeCount - 1L, retained);
        Assert.Equal(0L, privateTables);
        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.Empty(host.ChangeTracker.Entries());
    }

    private static ImageContext CreateContext(
        ProviderDatabase database,
        bool limited
    ) => database.CreateContext<ImageContext>(
        options => new ImageContext(options),
        limited
            ? options => options.QueryLimits(new GraphQueryOptions { MaxRetainedSearchStates = RetainedLimit })
            : null);

    private static async Task SeedAsync(
        ProviderDatabase database,
        CancellationToken cancellationToken
    )
    {
        await using var seed = CreateContext(database, limited: false);
        await seed.Database.EnsureCreatedAsync(cancellationToken);
        await using var transaction = await seed.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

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

        await ProviderExplicitKeys.SaveAsync<ImageEdge>(
            seed,
            () => seed.SaveGraphHostChangesAsync(seed.SaveChangesAsync, cancellationToken),
            cancellationToken);

        await transaction.CommitAsync(cancellationToken);
    }

    private static async Task<long> CountPrivateTablesAsync(
        DbContext context,
        ProviderTarget target,
        CancellationToken cancellationToken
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

        // WHY: Every test session holds exclusive catalog locks on its own temporary tables until its transaction ends;
        // a locking scan of tempdb.sys.tables then waits on parallel sessions doing the same and deadlocks (captured on
        // SQL Server 2025). NOLOCK reads the catalog without those waits; the session filter keeps the count exact.
        command.CommandText = true switch
        {
            _ when target.IsSqlite => """
            SELECT COUNT(*)
            FROM sqlite_temp_master
            WHERE type = 'table' AND (name GLOB 'dg_before_*' OR name GLOB 'dg_current_*' OR
            name GLOB 'dg_owners_*')
            """,
            _ when target.IsPostgres => """
            SELECT COUNT(*)
            FROM pg_catalog.pg_class
            WHERE relkind = 'r' AND relnamespace = pg_my_temp_schema() AND (relname LIKE 'dg_before_%' OR
            relname LIKE 'dg_current_%' OR relname LIKE 'dg_owners_%')
            """,
            _ => """
                SELECT COUNT_BIG(*)
                FROM tempdb.sys.tables WITH (NOLOCK)
                WHERE (name LIKE '#dg[_]before[_]%' OR name LIKE '#dg[_]current[_]%' OR name
                LIKE '#dg[_]owners[_]%') AND CHARINDEX('___', name) > 0 AND object_id =
                OBJECT_ID(N'tempdb..' + LEFT(name, CHARINDEX('___', name) - 1))
                """,
        };

        var count = await command.ExecuteScalarAsync(cancellationToken);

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

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class ImageGraph : GraphAccess<long, long, long>;

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class ImageNode
    {
        public long Id { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class ImageEdge
    {
        public long Id { get; set; }
        public long Source { get; set; }
        public long Target { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class ImagePrefix
    {
        public long Id { get; set; }
        public string Value { get; set; } = string.Empty;
    }
}
