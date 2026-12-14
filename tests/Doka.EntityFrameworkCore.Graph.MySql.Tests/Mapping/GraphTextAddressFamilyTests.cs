namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Joins the native text and binary column domains that form one private proof address coordinate.</summary>
public sealed class GraphTextAddressFamilyTests
{
    private readonly GraphDatabaseFixture _fixture;

    public GraphTextAddressFamilyTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    public static TheoryData<string, string, string?, string, string?> Families()
    {
        var cases = new TheoryData<string, string, string?, string, string?>();

        foreach (var target in GraphDirectReadTests.SelectedTargets)
        {
            cases.Add(target, "varchar(32)", "utf8mb4_bin", "varchar(32)", "utf8mb4_bin");
            cases.Add(target, "varchar(32)", "utf8mb4_bin", "varchar(40)", "utf8mb4_bin");
            cases.Add(target, "varchar(32)", "utf8mb4_bin", "char(32)", "utf8mb4_bin");
            cases.Add(target, "varchar(32)", "utf8mb4_bin", "varchar(32)", "utf8mb4_unicode_ci");
            cases.Add(target, "varchar(32)", "utf8mb4_bin", "varchar(32)", "latin1_bin");
            cases.Add(target, "varbinary(16)", null, "varbinary(16)", null);
            cases.Add(target, "enum('a','b')", "utf8mb4_bin", "enum('a','b')", "utf8mb4_bin");
            cases.Add(target, "enum('a','b')", "utf8mb4_bin", "enum('a','b','c')", "utf8mb4_bin");
            cases.Add(target, "varbinary(16)", null, "varbinary(32)", null);
        }

        return cases;
    }

    /// <summary>
    /// Edge endpoint columns may be longer than their text or binary node key, or list more ENUM members.
    /// The model keeps native foreign keys and initializes edge proofs over stored rows. A different collation,
    /// character set or fixed-length CHAR against a VARCHAR key changes comparison semantics. The model rejects
    /// these combinations before creating tables.
    /// </summary>
    [Theory]
    [MemberData(nameof(Families))]
    public async Task CreateDatabaseAsync_EndpointTextDomain_KeepsTheForeignKeyOnlyForTheSameComparison(
        string target,
        string nodeType,
        string? nodeCollation,
        string edgeType,
        string? edgeCollation
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var sameComparison = StringComparer.Ordinal.Equals(nodeCollation, edgeCollation)
            && nodeType.StartsWith("var", StringComparison.Ordinal)
            == edgeType.StartsWith("var", StringComparison.Ordinal);

        Exception? initialization = null;
        IReadOnlyCollection<GraphSchemaIntegrityObligation>? obligations = null;
        long foreignKeys = -1;

        // Act
        var creation = await Record.ExceptionAsync(async () =>
        {
            await using var database = await _fixture.CreateDatabaseAsync(
                target,
                model => Configure(model, nodeType, nodeCollation, edgeType, edgeCollation),
                hostFilters: false,
                accessRuleFilter: false,
                cancellationToken: cancellationToken);

            await using var context = database.CreateContext();
            obligations = GraphBinding
                .Create(context, typeof(TextFamilyGraph))
                .Descriptor
                .IntegrityObligations;

            foreignKeys = await context
                .Database
                .SqlQueryRaw<long>(
                    "SELECT COUNT(*) AS `Value` FROM information_schema.REFERENTIAL_CONSTRAINTS "
                    + "WHERE CONSTRAINT_SCHEMA = DATABASE() AND TABLE_NAME = 'TextFamilyEdges'")
                .SingleAsync(cancellationToken);

            await context.Database.ExecuteSqlRawAsync(
                "INSERT INTO `TextFamilyNodes` (`Id`,`Code`) VALUES (1,'a'),(2,'b')",
                cancellationToken);

            await context.Database.ExecuteSqlRawAsync(
                "INSERT INTO `TextFamilyEdges` (`Id`,`From`,`To`) VALUES (1,'a','b')",
                cancellationToken);

            await using var transaction = await context.Database.BeginTransactionAsync(
                IsolationLevel.RepeatableRead,
                cancellationToken);

            initialization = await Record.ExceptionAsync(() => context
                .Graph<TextFamilyGraph>()
                .InGraph(7L)
                .Structural()
                .Maintenance()
                .InitializePrivateProofsAsync(cancellationToken));
        });

        // Assert
        if (sameComparison)
        {
            Assert.Null(creation);
            Assert.Null(initialization);
            Assert.Equal(2L, foreignKeys);
            Assert.DoesNotContain(GraphSchemaIntegrityObligation.NativeRelationshipIntegrity, obligations!);
        }
        else
        {
            var mapping = Assert.IsType<GraphMappingException>(creation);
            Assert.Equal(GraphMappingFailureReason.NativeFacetUnsupported, mapping.Reason);
            Assert.Equal("Canonical coordinates have incompatible native conversions or equality.", mapping.Message);
        }
    }

    private static void Configure(
        ModelBuilder model,
        string nodeType,
        string? nodeCollation,
        string edgeType,
        string? edgeCollation
    )
    {
        var node = model
            .Entity<TextFamilyNode>()
            .ToTable("TextFamilyNodes")
            .UseStorageEngine("InnoDB");

        node.HasKey(row => row.Id);
        node
            .Property(row => row.Id)
            .ValueGeneratedNever();

        node
            .Property(row => row.Code)
            .HasColumnType(nodeType)
            .UseCollation(nodeCollation);

        var edge = model
            .Entity<TextFamilyEdge>()
            .ToTable("TextFamilyEdges")
            .UseStorageEngine("InnoDB");

        edge.HasKey(row => row.Id);
        edge
            .Property(row => row.Id)
            .ValueGeneratedNever();

        edge
            .Property(row => row.From)
            .HasColumnType(edgeType)
            .UseCollation(edgeCollation);

        edge
            .Property(row => row.To)
            .HasColumnType(edgeType)
            .UseCollation(edgeCollation);

        model.HasGraph<TextFamilyGraph>(graph =>
        {
            graph
                .HasIdentity("text.address.family")
                .IsDirected()
                .FixedInstance(7L)
                .PrivateInstanceProofs(proof => proof
                    .Version()
                    .Incarnation()
                    .ToTable("TextFamilyInstanceProofs"));

            graph.Nodes<TextFamilyNode>(source => source.HasNodeKey(row => row.Code));
            graph.Edges<TextFamilyEdge>(source => source
                .HasSource(row => row.From)
                .HasTarget(row => row.To)
                .PrivateProofs(proof => proof
                    .Version()
                    .Incarnation()
                    .ToTable("TextFamilyEdgeProofs")));
        });
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class TextFamilyGraph : GraphAccess<long, string>;

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class TextFamilyNode
    {
        public long Id { get; set; }
        public string Code { get; set; } = string.Empty;
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class TextFamilyEdge
    {
        public long Id { get; set; }
        public string From { get; set; } = string.Empty;
        public string To { get; set; } = string.Empty;
    }
}
