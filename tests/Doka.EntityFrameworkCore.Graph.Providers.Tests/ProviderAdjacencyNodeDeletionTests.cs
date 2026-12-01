namespace Doka.Graph.Providers.Tests;

/// <summary>Keeps integrated adjacency consistent when the Host deletes a node that still has edges.</summary>
public sealed class ProviderAdjacencyNodeDeletionTests
{
    private readonly ProviderDatabaseFixture _fixture;

    public ProviderAdjacencyNodeDeletionTests(
        ProviderDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>
    /// Each selected profile whose Host schema can cascade both edge endpoints, with each Host delete path.
    /// </summary>
    public static TheoryData<string, string> DeletionCases
    {
        get
        {
            var cases = new TheoryData<string, string>();

            // WHY: SQL Server rejects a Host edge with two cascading foreign keys to the same node table (Msg 1785),
            // so the Host cascade model itself only exists on the other engines.
            foreach (var target in ProviderTarget
                .Selected()
                .Where(target => !target.IsSqlServer))
            {
                cases.Add(target.Alias, "host-save");
                cases.Add(target.Alias, "raw-sql");
            }

            return cases;
        }
    }

    /// <summary>Each selected profile, including SQL Server, with each Host delete path.</summary>
    public static TheoryData<string, string> AllDeletionCases
    {
        get
        {
            var cases = new TheoryData<string, string>();

            foreach (var target in ProviderTarget.Selected())
            {
                cases.Add(target.Alias, "host-save");
                cases.Add(target.Alias, "raw-sql");
            }

            return cases;
        }
    }

    /// <summary>
    /// A Host cascade from nodes to edges also removes the edges' adjacency rows, through both Host delete paths.
    /// </summary>
    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(DeletionCases))]
    public async Task NodeDelete_HostCascadeEdges_RemovesEdgesAndAdjacency(
        string target,
        string path
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var host = database.CreateContext<CascadeContext>(options => new CascadeContext(options));
        await SeedAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        var arcsBefore = await CountAsync(host, "CascadeAdjacencyMultiArc", cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(() => DeleteNodeAsync(host, path, 2, cancellationToken));
        host.ChangeTracker.Clear();
        var nodes = await CountAsync(host, "DeletionNodes", cancellationToken);
        var edges = await CountAsync(host, "DeletionEdges", cancellationToken);
        var owners = await CountAsync(host, "CascadeAdjacencyMultiOwner", cancellationToken);
        var arcs = await CountAsync(host, "CascadeAdjacencyMultiArc", cancellationToken);
        var reached = await Scope<CascadeGraph>(host)
            .ReachableFrom(1L)
            .Select(node => node.Key)
            .ToListAsync(cancellationToken);

        // Assert
        Assert.Null(failure);
        Assert.Equal(2L, arcsBefore);
        Assert.Equal(2L, nodes);
        Assert.Equal(0L, edges);
        Assert.Equal(0L, owners);
        Assert.Equal(0L, arcs);
        Assert.Empty(reached);
    }

    /// <summary>
    /// Without a Host relationship the Graph's own endpoint key rejects the delete and leaves adjacency unchanged.
    /// </summary>
    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(DeletionCases))]
    public async Task NodeDelete_GraphGuardedEdges_IsRejectedAndKeepsAdjacency(
        string target,
        string path
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var host = database.CreateContext<GuardedContext>(options => new GuardedContext(options));
        await SeedAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        await transaction.CreateSavepointAsync("before_node_delete", cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(() => DeleteNodeAsync(host, path, 2, cancellationToken));
        await transaction.RollbackToSavepointAsync("before_node_delete", cancellationToken);
        host.ChangeTracker.Clear();
        var nodes = await CountAsync(host, "DeletionNodes", cancellationToken);
        var edges = await CountAsync(host, "DeletionEdges", cancellationToken);
        var arcs = await CountAsync(host, "GuardedAdjacencyMultiArc", cancellationToken);
        var reached = await Scope<GuardedGraph>(host)
            .ReachableFrom(1L)
            .Select(node => node.Key)
            .ToListAsync(cancellationToken);

        // Assert
        Assert.True(failure is DbException or DbUpdateException { InnerException: DbException });
        Assert.Equal(3L, nodes);
        Assert.Equal(2L, edges);
        Assert.Equal(2L, arcs);
        Assert.Equal(new long[] { 2, 3 }, reached.Order());
    }

    /// <summary>
    /// A single Host cascade path removes only the cascaded edge and its adjacency rows; the other edge stays reachable.
    /// </summary>
    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(AllDeletionCases))]
    public async Task NodeDelete_SingleHostCascadePath_RemovesOnlyTheCascadedAdjacency(
        string target,
        string path
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var host =
            database.CreateContext<SingleCascadeContext>(options => new SingleCascadeContext(options));

        await SeedAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(() => DeleteNodeAsync(host, path, 1, cancellationToken));
        host.ChangeTracker.Clear();
        var nodes = await CountAsync(host, "DeletionNodes", cancellationToken);
        var edges = await CountAsync(host, "DeletionEdges", cancellationToken);
        var owners = await CountAsync(host, "SingleAdjacencyMultiOwner", cancellationToken);
        var arcs = await CountAsync(host, "SingleAdjacencyMultiArc", cancellationToken);
        var reached = await Scope<SingleCascadeGraph>(host)
            .ReachableFrom(2L)
            .Select(node => node.Key)
            .ToListAsync(cancellationToken);

        // Assert
        Assert.Null(failure);
        Assert.Equal(2L, nodes);
        Assert.Equal(1L, edges);
        Assert.Equal(1L, owners);
        Assert.Equal(1L, arcs);
        Assert.Equal(new long[] { 3 }, reached);
    }

    /// <summary>
    /// Arc endpoint witnesses cascade everywhere except on SQL Server, which forbids two cascade paths; a null action
    /// expects the native default.
    /// </summary>
    [Theory]
    [InlineData("sqlserver", "[F0]", null)]
    [InlineData("sqlserver", "[T0]", null)]
    [InlineData("postgres", "\"F0\"", "ON DELETE CASCADE")]
    [InlineData("postgres", "\"T0\"", "ON DELETE CASCADE")]
    [InlineData("sqlite", "\"F0\"", "ON DELETE CASCADE")]
    [InlineData("sqlite", "\"T0\"", "ON DELETE CASCADE")]
    public void GenerateCreateScript_ArcEndpointWitness_UsesTheProviderDeleteAction(
        string provider,
        string column,
        string? action
    )
    {
        // Arrange
        var options = new DbContextOptionsBuilder<SingleCascadeContext>();
        _ = provider switch
        {
            "sqlserver" => options.UseSqlServer("Server=offline;Database=GraphDeletion", native => native.UseGraphs()),
            "postgres" => options.UseNpgsql("Host=offline;Database=GraphDeletion", native => native.UseGraphs()),
            _ => options.UseSqlite("Data Source=:memory:", native => native.UseGraphs()),
        };

        using var host = new SingleCascadeContext(options.Options);

        // Act
        var script = host.Database.GenerateCreateScript();

        // Assert
        var witness = Assert.Single(
            script.Split('\n'),
            line => line.Contains("FOREIGN KEY (" + column + ")", StringComparison.Ordinal));

        if (action is null)
        {
            // WHY: EF omits the clause for NoAction; the SQL Server default action is NO ACTION.
            // https://learn.microsoft.com/sql/t-sql/statements/create-table-transact-sql
            Assert.DoesNotContain("ON DELETE", witness, StringComparison.Ordinal);
        }
        else
        {
            Assert.Contains(action, witness, StringComparison.Ordinal);
        }
    }

    private static GraphScope<long, long, long> Scope<TGraph>(
        DeletionContext host
    )
        where TGraph : GraphAccess<long, long, long>, new() => host
        .Graph<TGraph>()
        .InGraph(1L)
        .Structural();

    private static async Task DeleteNodeAsync(
        DeletionContext host,
        string path,
        long id,
        CancellationToken cancellationToken
    )
    {
        if (path == "host-save")
        {
            host.Nodes.Remove(await host.Nodes.SingleAsync(row => row.Id == id, cancellationToken));
            await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, cancellationToken);

            return;
        }

        var sql = host.GetService<ISqlGenerationHelper>();
        var statement = "DELETE FROM "
            + sql.DelimitIdentifier("DeletionNodes")
            + " WHERE "
            + sql.DelimitIdentifier("Id")
            + " = "
            + id.ToString(CultureInfo.InvariantCulture);

        await host.Database.ExecuteSqlRawAsync(statement, cancellationToken);
    }

    private static async Task SeedAsync(
        DeletionContext host,
        CancellationToken cancellationToken
    )
    {
        await host.Database.EnsureCreatedAsync(cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        await host.RebuildAsync(cancellationToken);
        host.Nodes.AddRange(new DeletionNode { Id = 1 }, new DeletionNode { Id = 2 }, new DeletionNode { Id = 3 });
        host.Edges.AddRange(
            new DeletionEdge
            {
                Id = 1,
                FromId = 1,
                ToId = 2,
            },
            new DeletionEdge
            {
                Id = 2,
                FromId = 2,
                ToId = 3,
            });

        await ProviderExplicitKeys.SaveAsync<DeletionEdge>(
            host,
            () => host.SaveGraphHostChangesAsync(host.SaveChangesAsync, cancellationToken),
            cancellationToken);

        await transaction.CommitAsync(cancellationToken);
        host.ChangeTracker.Clear();
    }

    private static async Task<long> CountAsync(
        DbContext host,
        string table,
        CancellationToken cancellationToken
    )
    {
        await using var command = host
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = host.Database.CurrentTransaction?.GetDbTransaction();
        command.CommandText = "SELECT COUNT(*) FROM "
            + host
                .GetService<ISqlGenerationHelper>()
                .DelimitIdentifier(table);

        return Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken), CultureInfo.InvariantCulture);
    }

    private abstract class DeletionContext : DbContext
    {
        protected DeletionContext(
            DbContextOptions options
        )
            : base(options) { }

        internal DbSet<DeletionNode> Nodes => Set<DeletionNode>();
        internal DbSet<DeletionEdge> Edges => Set<DeletionEdge>();

        internal abstract Task RebuildAsync(
            CancellationToken cancellationToken
        );

        protected static void MapRows(
            ModelBuilder model
        )
        {
            var nodes = model.Entity<DeletionNode>();
            nodes
                .ToTable("DeletionNodes")
                .HasKey(row => row.Id);

            nodes
                .Property(row => row.Id)
                .ValueGeneratedNever();

            var edges = model.Entity<DeletionEdge>();
            edges
                .ToTable("DeletionEdges")
                .HasKey(row => row.Id);

            edges
                .Property(row => row.Id)
                .ValueGeneratedNever();
        }
    }

    /// <summary>Binds both edge endpoints through Host navigations whose relationships cascade.</summary>
    private sealed class CascadeContext : DeletionContext
    {
        public CascadeContext(
            DbContextOptions<CascadeContext> options
        )
            : base(options) { }

        internal override Task RebuildAsync(
            CancellationToken cancellationToken
        ) => this
            .Graph<CascadeGraph>()
            .InGraph(1L)
            .Maintenance()
            .RebuildAsync(cancellationToken);

        protected override void OnModelCreating(
            ModelBuilder model
        )
        {
            MapRows(model);
            var edges = model.Entity<DeletionEdge>();
            edges
                .HasOne(row => row.From)
                .WithMany()
                .HasForeignKey(row => row.FromId)
                .OnDelete(DeleteBehavior.Cascade);

            edges
                .HasOne(row => row.To)
                .WithMany()
                .HasForeignKey(row => row.ToId)
                .OnDelete(DeleteBehavior.Cascade);

            model.HasGraph<CascadeGraph>(graph =>
            {
                graph
                    .HasIdentity("providers.adjacency-node-deletion.cascade")
                    .FixedInstance(1L)
                    .IsDirected()
                    .IsMultigraph();

                graph.Nodes<DeletionNode>(node => node.HasNodeKey(row => row.Id));
                graph.Edges<DeletionEdge>(edge => edge
                    .HasEdgeKey(row => row.Id)
                    .HasSourceReference(row => row.From)
                    .HasTargetReference(row => row.To));

                graph.Adjacency(storage => storage.ToTables("CascadeAdjacency"));
            });
        }
    }

    /// <summary>Cascades edges from their source node only, as a single Host cascade path every engine accepts.</summary>
    private sealed class SingleCascadeContext : DeletionContext
    {
        public SingleCascadeContext(
            DbContextOptions<SingleCascadeContext> options
        )
            : base(options) { }

        internal override Task RebuildAsync(
            CancellationToken cancellationToken
        ) => this
            .Graph<SingleCascadeGraph>()
            .InGraph(1L)
            .Maintenance()
            .RebuildAsync(cancellationToken);

        protected override void OnModelCreating(
            ModelBuilder model
        )
        {
            MapRows(model);
            var edges = model.Entity<DeletionEdge>();
            edges
                .HasOne(row => row.From)
                .WithMany()
                .HasForeignKey(row => row.FromId)
                .OnDelete(DeleteBehavior.Cascade);

            edges
                .HasOne(row => row.To)
                .WithMany()
                .HasForeignKey(row => row.ToId)
                .OnDelete(DeleteBehavior.NoAction);

            model.HasGraph<SingleCascadeGraph>(graph =>
            {
                graph
                    .HasIdentity("providers.adjacency-node-deletion.single")
                    .FixedInstance(1L)
                    .IsDirected()
                    .IsMultigraph();

                graph.Nodes<DeletionNode>(node => node.HasNodeKey(row => row.Id));
                graph.Edges<DeletionEdge>(edge => edge
                    .HasEdgeKey(row => row.Id)
                    .HasSourceReference(row => row.From)
                    .HasTargetReference(row => row.To));

                graph.Adjacency(storage => storage.ToTables("SingleAdjacency"));
            });
        }
    }

    /// <summary>Binds both edge endpoints through scalar Graph references without Host relationships.</summary>
    private sealed class GuardedContext : DeletionContext
    {
        public GuardedContext(
            DbContextOptions<GuardedContext> options
        )
            : base(options) { }

        internal override Task RebuildAsync(
            CancellationToken cancellationToken
        ) => this
            .Graph<GuardedGraph>()
            .InGraph(1L)
            .Maintenance()
            .RebuildAsync(cancellationToken);

        protected override void OnModelCreating(
            ModelBuilder model
        )
        {
            MapRows(model);
            var edges = model.Entity<DeletionEdge>();
            edges.Ignore(row => row.From);
            edges.Ignore(row => row.To);

            model.HasGraph<GuardedGraph>(graph =>
            {
                graph
                    .HasIdentity("providers.adjacency-node-deletion.guarded")
                    .FixedInstance(1L)
                    .IsDirected()
                    .IsMultigraph();

                graph.Nodes<DeletionNode>(node => node.HasNodeKey(row => row.Id));
                graph.Edges<DeletionEdge>(edge => edge
                    .HasEdgeKey(row => row.Id)
                    .HasSource(row => row.FromId)
                    .HasTarget(row => row.ToId));

                graph.Adjacency(storage => storage.ToTables("GuardedAdjacency"));
            });
        }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class CascadeGraph : GraphAccess<long, long, long>;

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class SingleCascadeGraph : GraphAccess<long, long, long>;

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class GuardedGraph : GraphAccess<long, long, long>;

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class DeletionNode
    {
        public long Id { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class DeletionEdge
    {
        public long Id { get; set; }
        public long FromId { get; set; }
        public long ToId { get; set; }
        public DeletionNode From { get; set; } = null!;
        public DeletionNode To { get; set; } = null!;
    }
}
