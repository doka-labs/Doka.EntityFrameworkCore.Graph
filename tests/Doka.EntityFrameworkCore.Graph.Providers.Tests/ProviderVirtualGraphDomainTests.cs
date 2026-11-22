namespace Doka.Graph.Providers.Tests;

/// <summary>Preserves native graph-scope equality across physical and virtual canonical coordinates.</summary>
public sealed class ProviderVirtualGraphDomainTests
{
    private readonly ProviderDatabaseFixture _fixture;

    public ProviderVirtualGraphDomainTests(
        ProviderDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Checks exact virtual coordinates and native case aliases against every selected provider.</summary>
    public static TheoryData<string, string> Scopes
    {
        get
        {
            var data = new TheoryData<string, string>();

            var targets = ProviderTarget.Selected();

            // WHY: Keep the selected IReadOnlyList indexed while expanding its targets into theory cases in selection
            // order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                var target = targets[index];

                data.Add(target.Alias, "ALPHA");
                data.Add(target.Alias, "alpha");
            }

            return data;
        }
    }

    /// <summary>A virtual scope uses the physical family's collation before graph and node participation.</summary>
    [Theory]
    [MemberData(nameof(Scopes))]
    public async Task CompareAsync_VirtualGraph_CoordinateUsesTheObservedPhysicalFamily(
        string target,
        string scope
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var host = database.CreateContext<DomainContext>(options => new DomainContext(options));
        await InitializeAsync(host, database.Target, cancellationToken);
        await using var transaction =
            await host.Database.BeginTransactionAsync(database.Target.ReadIsolation, cancellationToken);

        var graph = host
            .Graph<DomainGraph>()
            .InGraph(new DomainScope(scope, 7));

        // Act
        var native = await CompareAsync(host, database.Target, true, cancellationToken);
        var defaultComparison = await CompareAsync(host, database.Target, false, cancellationToken);
        var present = await graph.ContainsNodeAsync(1L, cancellationToken);
        var nodes = await graph
            .Nodes
            .Select(node => node.Key)
            .ToListAsync(cancellationToken);

        var reached = await graph
            .ReachableFrom(1L)
            .Select(node => node.Key)
            .ToListAsync(cancellationToken);

        var path = await graph
            .PathsBetween(1L, 2L)
            .FindAsync(cancellationToken);

        // Assert
        Assert.Equal(1L, native);

        if (!database.Target.IsSqlServer)
        {
            Assert.Equal(0L, defaultComparison);
        }

        Assert.True(present);
        Assert.Equal(new long[] { 1, 2 }, nodes.Order());
        Assert.Equal(2L, Assert.Single(reached));
        Assert.Single(path.Path!);
        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    /// <summary>Independent scopes compose without sharing or overwriting typed scalar parameter values.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task ToListAsync_TwoNativeGraphScopes_KeepIndependentParameterBindings(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var host = database.CreateContext<DomainContext>(options => new DomainContext(options));
        await InitializeAsync(host, database.Target, cancellationToken);
        await using var transaction =
            await host.Database.BeginTransactionAsync(database.Target.ReadIsolation, cancellationToken);

        var alpha = host
            .Graph<DomainGraph>()
            .InGraph(new DomainScope("alpha", 7));

        var beta = host
            .Graph<DomainGraph>()
            .InGraph(new DomainScope("beta", 7));

        // Act
        var forward = await alpha
            .Nodes
            .WhereExists(beta.Nodes, (left, right) => left.Key == right.Key)
            .Select(node => node.Key)
            .ToListAsync(cancellationToken);

        var reverse = await beta
            .Nodes
            .WhereExists(alpha.Nodes, (left, right) => left.Key == right.Key)
            .Select(node => node.Key)
            .ToListAsync(cancellationToken);

        // Assert
        Assert.Equal(new long[] { 1, 2 }, forward.Order());
        Assert.Equal(new long[] { 1, 2 }, reverse.Order());
        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    /// <summary>A false native comparison cannot turn a virtual source into a participating graph.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task ContainsNodeAsync_UnrelatedGraphScope_IsRejectedBeforeNodeParticipation(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var host = database.CreateContext<DomainContext>(options => new DomainContext(options));
        await InitializeAsync(host, database.Target, cancellationToken);
        await using var transaction =
            await host.Database.BeginTransactionAsync(database.Target.ReadIsolation, cancellationToken);

        var graph = host
            .Graph<DomainGraph>()
            .InGraph(new DomainScope("other", 7));

        // Act
        var failure = await Record.ExceptionAsync(() => graph.ContainsNodeAsync(1L, cancellationToken));

        // Assert
        Assert.Equal(
            GraphReferenceRole.Graph,
            Assert.IsType<GraphReferenceException>(failure)
                .Role);

        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    /// <summary>Closed Graph scalar receipts do not authorize an arbitrary Host scalar SQL relation.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task LongCountAsync_UnknownHostScalarSqlRoot_RemainsUnqualified(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var host = database.CreateContext<DomainContext>(options => new DomainContext(options));
        await InitializeAsync(host, database.Target, cancellationToken);
        await using var transaction =
            await host.Database.BeginTransactionAsync(database.Target.ReadIsolation, cancellationToken);

        var unknown = host.Database.SqlQueryRaw<long>("SELECT 7 AS \"Value\"");
        var joined = host
            .Set<DomainNode>()
            .Join(unknown, row => row.Id, id => id, (row, id) => row);

        var graph = host
            .Graph<DomainGraph>()
            .InGraph(new DomainScope("alpha", 7));

        var query = graph
            .Host(joined)
            .GraphWhereExists(graph.Nodes, (row, node) => row.Id == node.Key);

        // Act
        var failure = await Record.ExceptionAsync(() => query.LongCountAsync(cancellationToken));

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.QualificationUndetermined,
            Assert.IsType<GraphQueryException>(failure)
                .Reason);

        Assert.Empty(host.ChangeTracker.Entries());
    }

    private static async Task InitializeAsync(
        DomainContext host,
        ProviderTarget target,
        CancellationToken cancellationToken
    )
    {
        await host.Database.EnsureCreatedAsync(cancellationToken);
        await host.Database.OpenConnectionAsync(cancellationToken);
        var sql = host.GetService<ISqlGenerationHelper>();

        if (target.IsPostgres)
        {
            // WHY: The property intentionally leaves collation unknown in EF. The real schema selects
            // a collation outside search_path, so qualification must observe and quote its actual schema.
            await using var alteration = host
                .Database
                .GetDbConnection()
                .CreateCommand();

            alteration.CommandText = $$"""
                ALTER TABLE {{sql.DelimitIdentifier("DomainInstances")}}
                ALTER COLUMN {{sql.DelimitIdentifier("Family")}} TYPE text COLLATE
                {{sql.DelimitIdentifier("domain_ci", "graph_domain")}}
                """;

            await alteration.ExecuteNonQueryAsync(cancellationToken);
        }

        await using var command = host
            .Database
            .GetDbConnection()
            .CreateCommand();

        var family = command.CreateParameter();
        family.ParameterName = "family";
        family.Value = "Alpha";
        command.Parameters.Add(family);
        command.CommandText = $$"""
            INSERT INTO {{sql.DelimitIdentifier("DomainInstances")}}
            ({{sql.DelimitIdentifier("Family")}}, {{sql.DelimitIdentifier("Id")}})
            VALUES (@family, 7), ('Beta', 7)
            """;

        await command.ExecuteNonQueryAsync(cancellationToken);
        command.Parameters.Clear();
        command.CommandText = $$"""
            INSERT INTO {{sql.DelimitIdentifier("DomainNodes")}}
            ({{sql.DelimitIdentifier("GraphId")}}, {{sql.DelimitIdentifier("Id")}})
            VALUES (7, 1), (7, 2)
            """;

        await command.ExecuteNonQueryAsync(cancellationToken);
        command.CommandText = $$"""
            INSERT INTO {{sql.DelimitIdentifier("DomainOtherNodes")}}
            ({{sql.DelimitIdentifier("GraphId")}}, {{sql.DelimitIdentifier("Id")}})
            VALUES (7, 1), (7, 2)
            """;

        await command.ExecuteNonQueryAsync(cancellationToken);
        command.CommandText = $$"""
            INSERT INTO {{sql.DelimitIdentifier("DomainEdges")}}
            ({{sql.DelimitIdentifier("GraphId")}}, {{sql.DelimitIdentifier("FromId")}},
                {{sql.DelimitIdentifier("ToId")}})
            VALUES (7, 1, 2)
            """;

        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task<long> CompareAsync(
        DomainContext host,
        ProviderTarget target,
        bool qualified,
        CancellationToken cancellationToken
    )
    {
        var sql = host.GetService<ISqlGenerationHelper>();
        var collation = !qualified
            ? string.Empty
            : $$"""

            COLLATE {{
                (target.IsPostgres
                    ? sql.DelimitIdentifier("domain_ci", "graph_domain")
                    : sql.DelimitIdentifier(
                        target.IsSqlite
                            ? "NOCASE"
                            : "Latin1_General_100_CI_AS"))
            }}
            """;

        await using var command = host
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = host.Database.CurrentTransaction!.GetDbTransaction();
        command.CommandText = $$"""
            SELECT CAST(CASE WHEN @literal{{collation}} = @scope{{collation}} THEN 1 ELSE 0
            END AS bigint)
            """;

        var literal = command.CreateParameter();
        literal.ParameterName = "literal";
        literal.Value = "ALPHA";
        command.Parameters.Add(literal);
        var scope = command.CreateParameter();
        scope.ParameterName = "scope";
        scope.Value = "alpha";
        command.Parameters.Add(scope);
        var actual = await command.ExecuteScalarAsync(cancellationToken);

        return Convert.ToInt64(actual, CultureInfo.InvariantCulture);
    }

    /// <summary>Combines a virtual family discriminator with a stored graph coordinate.</summary>
    /// <param name="Family">The native graph family coordinate.</param>
    /// <param name="Id">The physical graph identifier.</param>
    public readonly record struct DomainScope(
        string Family,
        long Id
    );

    /// <summary>Selects the public graph access contract used by this independent model.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class DomainGraph : GraphAccess<DomainScope, long>;

    private sealed class DomainContext : DbContext
    {
        public DomainContext(
            DbContextOptions<DomainContext> options
        )
            : base(options) { }

        protected override void OnModelCreating(
            ModelBuilder model
        )
        {
            model
                .Entity<DomainInstance>()
                .ToTable("DomainInstances")
                .HasKey(row => new
                {
                    row.Family,
                    row.Id,
                });

            model
                .Entity<DomainInstance>()
                .Property(row => row.Id)
                .ValueGeneratedNever();

            var family = model
                .Entity<DomainInstance>()
                .Property(row => row.Family);

            if (Database.IsNpgsql())
            {
                family.HasColumnType("text");
                model.HasCollation("graph_domain", "domain_ci", "und-u-ks-level2", "icu", false);
            }
            else
            {
                family
                    .HasMaxLength(40)
                    .UseCollation(
                        Database.IsSqlite()
                            ? "NOCASE"
                            : "Latin1_General_100_CI_AS");
            }

            model
                .Entity<DomainNode>()
                .ToTable("DomainNodes")
                .HasKey(row => new
                {
                    row.GraphId,
                    row.Id,
                });

            model
                .Entity<DomainNode>()
                .Property(row => row.Id)
                .ValueGeneratedNever();

            model
                .Entity<DomainOtherNode>()
                .ToTable("DomainOtherNodes")
                .HasKey(row => new
                {
                    row.GraphId,
                    row.Id,
                });

            model
                .Entity<DomainOtherNode>()
                .Property(row => row.Id)
                .ValueGeneratedNever();

            model
                .Entity<DomainEdge>()
                .ToTable("DomainEdges")
                .HasKey(row => new
                {
                    row.GraphId,
                    row.FromId,
                    row.ToId,
                });

            var key = GraphKey.Components(
                (DomainScope value) => new
                {
                    value.Family,
                    value.Id,
                },
                parts => new DomainScope(parts.Family, parts.Id));

            model.HasGraph<DomainGraph>(graph =>
            {
                graph.IsDirected();
                graph.Instances<DomainInstance>(source => source.HasGraphKey(
                    key,
                    row => new
                    {
                        row.Family,
                        row.Id,
                    }));

                graph.Nodes<DomainNode>(source => source
                    .HasGraphKey(
                        key,
                        row => new
                        {
                            Family = "ALPHA",
                            Id = row.GraphId,
                        })
                    .HasNodeKey(row => row.Id));

                graph.Nodes<DomainOtherNode>(source => source
                    .HasGraphKey(
                        key,
                        row => new
                        {
                            Family = "BETA",
                            Id = row.GraphId,
                        })
                    .HasNodeKey(row => row.Id));

                graph.Edges<DomainEdge>(source => source
                    .HasGraphKey(
                        key,
                        row => new
                        {
                            Family = "ALPHA",
                            Id = row.GraphId,
                        })
                    .HasSource(row => row.FromId)
                    .HasTarget(row => row.ToId));
            });
        }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class DomainInstance
    {
        public string Family { get; set; } = string.Empty;
        public long Id { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class DomainNode
    {
        public long GraphId { get; set; }
        public long Id { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class DomainOtherNode
    {
        public long GraphId { get; set; }
        public long Id { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class DomainEdge
    {
        public long GraphId { get; set; }
        public long FromId { get; set; }
        public long ToId { get; set; }
    }
}
