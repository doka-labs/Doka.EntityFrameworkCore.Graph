namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>
/// Decides whether a window owner's copied edge kind can rely on a native owner reference to its edge's kind column.
/// </summary>
public sealed class GraphOwnerKindIntegrityTests
{
    private static readonly int[] s_checkViolations = [3819, 4025];
    private readonly GraphDatabaseFixture _fixture;

    public GraphOwnerKindIntegrityTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>
    /// A window owner kind column with the edge kind column's native type and discriminator literals needs no separate
    /// owner-kind integrity obligation; any other native type does.
    /// </summary>
    [Theory]
    [MemberData(nameof(KindCases))]
    public async Task Descriptor_WindowOwnerKindColumn_RequiresOwnerKindIntegrityOnlyForAnotherNativeDomain(
        string target,
        bool sameDomain
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, sameDomain),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();

        // Act
        var obligations = GraphBinding.Create(context, typeof(KindGraph))
            .Descriptor.IntegrityObligations;

        // Assert
        Assert.Equal(!sameDomain, obligations.Contains(GraphSchemaIntegrityObligation.OwnerKindIntegrity));
    }

    public static TheoryData<string, GraphKind> GraphKinds()
    {
        var cases = new TheoryData<string, GraphKind>();

        foreach (var target in GraphDirectReadTests.SelectedTargets)
        {
            cases.Add(target, GraphKind.Directed);
            cases.Add(target, GraphKind.Undirected);
            cases.Add(target, GraphKind.Mixed);
        }

        return cases;
    }

    /// <summary>
    /// The window owner's kind column gets a native CHECK for the graph's own kind: a directed or undirected graph
    /// admits only its single discriminator, a mixed graph admits both; a window with an admitted kind is stored and
    /// any other discriminator value is rejected by the server.
    /// </summary>
    [Theory]
    [MemberData(nameof(GraphKinds))]
    public async Task CreateDatabaseAsync_WindowOwnerKindColumn_AdmitsOnlyTheGraphsKinds(
        string target,
        GraphKind kind
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, true, kind),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        var admitted = kind is GraphKind.Undirected
            ? (byte)EdgeKind.Undirected
            : (byte)EdgeKind.Directed;

        // Act
        var clause = await context
            .Database
            .SqlQueryRaw<string>(
                "SELECT c.CHECK_CLAUSE AS `Value` FROM information_schema.CHECK_CONSTRAINTS c "
                + "JOIN information_schema.TABLE_CONSTRAINTS t ON t.CONSTRAINT_SCHEMA = c.CONSTRAINT_SCHEMA "
                + "AND t.CONSTRAINT_NAME = c.CONSTRAINT_NAME AND t.CONSTRAINT_TYPE = 'CHECK' "
                + "WHERE c.CONSTRAINT_SCHEMA = DATABASE() AND t.TABLE_NAME = 'KindWindows'")
            .SingleAsync(cancellationToken);

        var outside = await Record.ExceptionAsync(() => context.Database.ExecuteSqlRawAsync(
            "INSERT INTO `KindWindows` (`StorageId`,`GraphId`,`From`,`To`,`Direction`) VALUES (2,7,1,2,9)",
            cancellationToken));

        var rejected = admitted == (byte)EdgeKind.Directed
            ? (byte)EdgeKind.Undirected
            : (byte)EdgeKind.Directed;

        var otherStatement =
            "INSERT INTO `KindWindows` (`StorageId`,`GraphId`,`From`,`To`,`Direction`) VALUES (3,7,1,2,"
            + rejected.ToString(CultureInfo.InvariantCulture)
            + ")";

        var other = kind is GraphKind.Mixed
            ? null
            : await Record.ExceptionAsync(() => context.Database.ExecuteSqlRawAsync(otherStatement, cancellationToken));

        var seed = "INSERT INTO `KindScopes` (`Id`) VALUES (7);"
            + "INSERT INTO `KindNodes` (`GraphId`,`Id`) VALUES (7,1),(7,2);"
            + "INSERT INTO `KindEdges` (`StorageId`,`GraphId`,`From`,`To`,`Direction`) VALUES (1,7,1,2,"
            + admitted.ToString(CultureInfo.InvariantCulture)
            + ");INSERT INTO `KindWindows` (`StorageId`,`GraphId`,`From`,`To`,`Direction`) VALUES (1,7,1,2,"
            + admitted.ToString(CultureInfo.InvariantCulture)
            + ")";

        await context.Database.ExecuteSqlRawAsync(seed, cancellationToken);

        var windowRows = await context
            .Database
            .SqlQueryRaw<long>("SELECT COUNT(*) AS `Value` FROM `KindWindows`")
            .SingleAsync(cancellationToken);

        // Assert
        Assert.Contains(
            kind is GraphKind.Mixed
                ? " in ("
                : " = ",
            clause.ToLowerInvariant(),
            StringComparison.Ordinal);

        // WHY: MySQL reports a violated CHECK as error 3819 (ER_CHECK_CONSTRAINT_VIOLATED) and MariaDB as 4025
        // (ER_CONSTRAINT_FAILED); a foreign key failure would carry another number.
        // https://dev.mysql.com/doc/mysql-errors/8.4/en/server-error-reference.html
        // https://mariadb.com/kb/en/mariadb-error-code-reference/
        Assert.Contains(
            Assert.IsType<MySqlException>(outside)
                .Number,
            s_checkViolations);

        if (kind is not GraphKind.Mixed)
        {
            Assert.Contains(
                Assert.IsType<MySqlException>(other)
                    .Number,
                s_checkViolations);
        }

        Assert.Equal(1L, windowRows);
    }

    public static TheoryData<string, bool> KindCases()
    {
        var cases = new TheoryData<string, bool>();

        foreach (var target in GraphDirectReadTests.SelectedTargets)
        {
            cases.Add(target, true);
            cases.Add(target, false);
        }

        return cases;
    }

    private static void Configure(
        ModelBuilder model,
        bool sameDomain
    ) => Configure(model, sameDomain, GraphKind.Directed);

    private static void Configure(
        ModelBuilder model,
        bool sameDomain,
        GraphKind kind
    )
    {
        ConfigureKindRows(model, sameDomain);

        var edgeKey = GraphKey.Components(
            (SimpleEdgeKey<long> key) => new
            {
                key.First,
                key.Second,
                key.Kind,
            },
            parts => new SimpleEdgeKey<long>(parts.First, parts.Second, parts.Kind));

        model.HasGraph<KindGraph>(graph =>
        {
            graph.HasIdentity("owner.kind.integrity");
            _ = kind switch
            {
                GraphKind.Directed => graph.IsDirected(),
                GraphKind.Undirected => graph.IsUndirected(),
                _ => graph.IsMixed(),
            };

            graph.Instances<KindScope>(source => source.HasGraphKey(row => row.Id));
            graph.Nodes<KindNode>(source => source
                .HasGraphKey(row => row.GraphId)
                .HasNodeKey(row => row.Id));

            graph.Edges<KindEdge>(source => source
                .HasGraphKey(row => row.GraphId)
                .HasSource(row => row.From)
                .HasTarget(row => row.To)
                .HasKind(row => row.Direction)
                .Validity(validity => validity
                    .MultipleIntervals()
                    .Intervals<KindWindow>(window => window
                        .GraphOwnedRows()
                        .HasGraphKey(row => row.GraphId)
                        .HasEdgeKey(
                            edgeKey,
                            row => new
                            {
                                First = row.From,
                                Second = row.To,
                                Kind = row.Direction,
                            })
                        .HasWindow(row => row.Start, row => row.End))));
        });
    }

    private static void ConfigureKindRows(
        ModelBuilder model,
        bool sameDomain
    )
    {
        model
            .Entity<KindScope>()
            .ToTable("KindScopes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<KindScope>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<KindNode>()
            .ToTable("KindNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.GraphId,
                row.Id,
            });

        model
            .Entity<KindEdge>()
            .ToTable("KindEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<KindEdge>()
            .Property(row => row.Direction)
            .HasConversion<byte>();

        model
            .Entity<KindWindow>()
            .ToTable("KindWindows")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        if (sameDomain)
        {
            model
                .Entity<KindWindow>()
                .Property(row => row.Direction)
                .HasConversion<byte>();
        }
        else
        {
            model
                .Entity<KindWindow>()
                .Property(row => row.Direction)
                .HasConversion<short>();
        }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class KindGraph : GraphAccess<long, long>;

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class KindScope
    {
        public long Id { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class KindNode
    {
        public long GraphId { get; set; }
        public long Id { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class KindEdge
    {
        public long StorageId { get; set; }
        public long GraphId { get; set; }
        public long From { get; set; }
        public long To { get; set; }
        public EdgeKind Direction { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class KindWindow
    {
        public long StorageId { get; set; }
        public long GraphId { get; set; }
        public long From { get; set; }
        public long To { get; set; }
        public EdgeKind Direction { get; set; }
        public DateTime? Start { get; set; }
        public DateTime? End { get; set; }
    }
}
