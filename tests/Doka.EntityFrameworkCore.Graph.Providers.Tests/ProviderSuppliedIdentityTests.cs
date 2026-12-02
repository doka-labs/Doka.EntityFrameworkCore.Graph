namespace Doka.Graph.Providers.Tests;

/// <summary>Writes supplied edge keys only into key columns whose server accepts a supplied value.</summary>
public sealed class ProviderSuppliedIdentityTests
{
    private readonly ProviderDatabaseFixture _fixture;

    public ProviderSuppliedIdentityTests(
        ProviderDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Gets a SQL Server IDENTITY and a PostgreSQL GENERATED ALWAYS key, which refuse a supplied value.</summary>
    public static TheoryData<string, string> RefusingKeys => Keys("identity", "always");

    /// <summary>Gets node key columns that refuse a supplied value on SQL Server and PostgreSQL.</summary>
    public static TheoryData<string, string> RefusingNodeKeys => Keys("node-identity", "node-always");

    /// <summary>Gets a SQL Server sequence default and a PostgreSQL BY DEFAULT identity, which take a supplied value.</summary>
    public static TheoryData<string, string> AcceptingKeys => Keys("sequence", "by-default");

    /// <summary>
    /// Selects the targets whose default edge key of the shared provider model takes a supplied key; SQL Server maps
    /// it as IDENTITY, whose rejection this class covers.
    /// </summary>
    public static TheoryData<string> SuppliedKeyTargets
    {
        get
        {
            var data = new TheoryData<string>();
            var selected = ProviderTarget.Selected();

            // WHY: Scan the indexed target selection in order when choosing the cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < selected.Count; index++)
            {
                if (!selected[index].IsSqlServer)
                {
                    data.Add(selected[index].Alias);
                }
            }

            return data;
        }
    }

    /// <summary>A supplied edge key for a key column that refuses it is rejected before any row is written.</summary>
    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(RefusingKeys))]
    public async Task EnsureAsync_SuppliedKeyForARefusingIdentity_IsRejectedBeforeAnyWrite(
        string target,
        string key
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var host =
            database.CreateContext<SuppliedKeyContext>(options => SuppliedKeyContext.Create(options, key));

        await host.Database.EnsureCreatedAsync(cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        await SeedNodesAsync(host, cancellationToken);
        var writer = Writer(host);

        // Act
        var failure = await Record.ExceptionAsync(() => writer
            .Edge(10L)
            .EnsureAsync(new EdgeInput<long>(1, 2), cancellationToken));

        var stored = await host.Edges.CountAsync(cancellationToken);

        // Assert
        var rejected = Assert.IsType<GraphQueryException>(failure);
        Assert.Equal(GraphQueryFailureReason.UnsupportedCombination, rejected.Reason);
        Assert.Equal(GraphErrorCode.OperationUnsupported, rejected.Code);
        Assert.Equal(0, stored);
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    /// <summary>A supplied node key for a key column that refuses it is rejected before any row is written.</summary>
    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(RefusingNodeKeys))]
    public async Task EnsureAsync_SuppliedNodeKeyForARefusingIdentity_IsRejectedBeforeAnyWrite(
        string target,
        string key
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var host =
            database.CreateContext<SuppliedKeyContext>(options => SuppliedKeyContext.Create(options, key));

        await host.Database.EnsureCreatedAsync(cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        var writer = Writer(host);

        // Act
        var failure = await Record.ExceptionAsync(() => writer
            .Node(3L)
            .EnsureAsync(cancellationToken));

        var stored = await host.Nodes.CountAsync(cancellationToken);

        // Assert
        var rejected = Assert.IsType<GraphQueryException>(failure);
        Assert.Equal(GraphQueryFailureReason.UnsupportedCombination, rejected.Reason);
        Assert.Equal(GraphErrorCode.OperationUnsupported, rejected.Code);
        Assert.Equal(0, stored);
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    /// <summary>
    /// A key column that takes a supplied value stores the supplied key of a named edge and generates the key of a
    /// created edge.
    /// </summary>
    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(AcceptingKeys))]
    public async Task EnsureAndCreateAsync_KeyThatTakesASuppliedValue_StoresSuppliedAndGeneratedKeys(
        string target,
        string key
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var host =
            database.CreateContext<SuppliedKeyContext>(options => SuppliedKeyContext.Create(options, key));

        await host.Database.EnsureCreatedAsync(cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        await SeedNodesAsync(host, cancellationToken);
        var writer = Writer(host);

        // Act
        var named = await writer
            .Edge(10L)
            .EnsureAsync(new EdgeInput<long>(1, 2), cancellationToken);

        var created = await writer.CreateEdgeAsync(new EdgeInput<long>(2, 1), cancellationToken);
        var stored = await host
            .Edges
            .AsNoTracking()
            .OrderBy(row => row.Source)
            .Select(row => new
            {
                row.Id,
                row.Source,
            })
            .ToListAsync(cancellationToken);

        // Assert
        Assert.Equal(GraphAddOutcome.Added, named.Outcome);
        Assert.Equal(10L, named.Edge.Key);
        Assert.NotEqual(10L, created.Key);
        Assert.Equal(
            [
                new
                {
                    Id = 10L,
                    Source = 1L,
                },
                new
                {
                    Id = created.Key,
                    Source = 2L,
                },
            ],
            stored);

        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    private static TheoryData<string, string> Keys(
        string sqlServer,
        string postgres
    )
    {
        var data = new TheoryData<string, string>();
        var selected = ProviderTarget.Selected();

        // WHY: Scan the indexed target selection in order when choosing the cases.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < selected.Count; index++)
        {
            if (selected[index].IsSqlServer)
            {
                data.Add(selected[index].Alias, sqlServer);
            }
            else if (selected[index].IsPostgres)
            {
                data.Add(selected[index].Alias, postgres);
            }
        }

        return data;
    }

    private static async Task SeedNodesAsync(
        SuppliedKeyContext host,
        CancellationToken cancellationToken
    )
    {
        host.Nodes.AddRange(new SuppliedKeyNode { Id = 1 }, new SuppliedKeyNode { Id = 2 });
        await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, cancellationToken);
        host.ChangeTracker.Clear();
    }

    private static GraphMutationWriter<long, long, long> Writer(
        SuppliedKeyContext host
    ) => host
        .Graph<SuppliedKeyGraph>()
        .InGraph(1L)
        .Structural()
        .Mutations();

    // WHY: EF Core caches one model per context type, so each key mapping has a context type of its own.
    private abstract class SuppliedKeyContext : DbContext
    {
        private readonly string _key;

        private protected SuppliedKeyContext(
            DbContextOptions<SuppliedKeyContext> options,
            string key
        )
            : base(options)
        {
            _key = key;
        }

        internal DbSet<SuppliedKeyNode> Nodes => Set<SuppliedKeyNode>();
        internal DbSet<SuppliedKeyEdge> Edges => Set<SuppliedKeyEdge>();

        internal static SuppliedKeyContext Create(
            DbContextOptions<SuppliedKeyContext> options,
            string key
        ) => key switch
        {
            "identity" => new IdentityKeyContext(options),
            "sequence" => new SequenceKeyContext(options),
            "always" => new AlwaysKeyContext(options),
            "node-identity" => new NodeIdentityKeyContext(options),
            "node-always" => new NodeAlwaysKeyContext(options),
            _ => new ByDefaultKeyContext(options),
        };

        protected override void OnModelCreating(
            ModelBuilder model
        )
        {
            var nodes = model.Entity<SuppliedKeyNode>();
            nodes
                .ToTable("SuppliedKeyNodes")
                .HasKey(row => row.Id);

            var nodeKey = nodes.Property(row => row.Id);

            switch (_key)
            {
                case "node-identity":
                    SqlServerPropertyBuilderExtensions.UseIdentityColumn(nodeKey);

                    break;
                case "node-always":
                    nodeKey.UseIdentityAlwaysColumn();

                    break;
                default:
                    nodeKey.ValueGeneratedNever();

                    break;
            }

            var edges = model.Entity<SuppliedKeyEdge>();
            edges
                .ToTable("SuppliedKeyEdges")
                .HasKey(row => row.Id);

            var id = edges.Property(row => row.Id);

            switch (_key)
            {
                case "identity":
                    SqlServerPropertyBuilderExtensions.UseIdentityColumn(id);

                    break;
                case "sequence":
                    // WHY: A sequence default generates the key when the insert omits it and keeps a supplied one.
                    model
                        .HasSequence<long>("SuppliedKeyEdgeIds")
                        .StartsAt(1000);

                    id.HasDefaultValueSql("NEXT VALUE FOR [SuppliedKeyEdgeIds]");

                    break;
                case "always":
                    id.UseIdentityAlwaysColumn();

                    break;
                case "by-default":
                    id.UseIdentityByDefaultColumn();

                    break;
            }

            model.HasGraph<SuppliedKeyGraph>(graph =>
            {
                graph
                    .HasIdentity("providers.supplied-key")
                    .FixedInstance(1L)
                    .IsDirected()
                    .IsMultigraph();

                graph.Nodes<SuppliedKeyNode>(node => node.HasNodeKey(row => row.Id));
                graph.Edges<SuppliedKeyEdge>(edge => edge
                    .HasEdgeKey(row => row.Id)
                    .HasSource(row => row.Source)
                    .HasTarget(row => row.Target));
            });
        }
    }

    private sealed class IdentityKeyContext : SuppliedKeyContext
    {
        public IdentityKeyContext(
            DbContextOptions<SuppliedKeyContext> options
        )
            : base(options, "identity") { }
    }

    private sealed class SequenceKeyContext : SuppliedKeyContext
    {
        public SequenceKeyContext(
            DbContextOptions<SuppliedKeyContext> options
        )
            : base(options, "sequence") { }
    }

    private sealed class AlwaysKeyContext : SuppliedKeyContext
    {
        public AlwaysKeyContext(
            DbContextOptions<SuppliedKeyContext> options
        )
            : base(options, "always") { }
    }

    private sealed class ByDefaultKeyContext : SuppliedKeyContext
    {
        public ByDefaultKeyContext(
            DbContextOptions<SuppliedKeyContext> options
        )
            : base(options, "by-default") { }
    }

    private sealed class NodeIdentityKeyContext : SuppliedKeyContext
    {
        public NodeIdentityKeyContext(
            DbContextOptions<SuppliedKeyContext> options
        )
            : base(options, "node-identity") { }
    }

    private sealed class NodeAlwaysKeyContext : SuppliedKeyContext
    {
        public NodeAlwaysKeyContext(
            DbContextOptions<SuppliedKeyContext> options
        )
            : base(options, "node-always") { }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class SuppliedKeyGraph : GraphAccess<long, long, long>;

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class SuppliedKeyNode
    {
        public long Id { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class SuppliedKeyEdge
    {
        public long Id { get; set; }
        public long Source { get; set; }
        public long Target { get; set; }
    }
}
