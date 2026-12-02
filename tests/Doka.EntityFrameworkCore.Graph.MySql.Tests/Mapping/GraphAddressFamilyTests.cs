namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Joins the native column domains that form one private proof address coordinate.</summary>
public sealed class GraphAddressFamilyTests
{
    private readonly GraphDatabaseFixture _fixture;

    public GraphAddressFamilyTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    public static TheoryData<string, string, string> Families()
    {
        var cases = new TheoryData<string, string, string>();

        foreach (var target in GraphDirectReadTests.SelectedTargets)
        {
            cases.Add(target, "decimal(10,2)", "decimal(10,2)");
            cases.Add(target, "decimal(10,2) unsigned", "decimal(10,2) unsigned");
            cases.Add(target, "decimal(10,2)", "decimal(12,2)");
            cases.Add(target, "decimal(10,2)", "decimal(10,4)");
            cases.Add(target, "decimal(10,2)", "decimal(10,2) unsigned");
            cases.Add(target, "decimal(10,2)", "decimal(12,4)");
            cases.Add(target, "decimal(10,2)", "decimal(12,4) unsigned");
            cases.Add(target, "decimal(10,2)", "double");
            cases.Add(target, "decimal(10,2)", "longtext");
            cases.Add(target, "decimal(65,0)", "decimal(65,30)");
        }

        return cases;
    }

    /// <summary>
    /// Edge endpoint columns may use another DECIMAL precision, scale or sign than their node key: the model qualifies,
    /// rows are stored and the edge proofs initialize, but Graph plans no native foreign key between the differing
    /// domains and verifies the relationship natively instead. Another base type is rejected while the model is built.
    /// </summary>
    [Theory]
    [MemberData(nameof(Families))]
    public async Task CreateDatabaseAsync_EndpointDecimalDomain_ReliesOnANativeForeignKeyOnlyForTheSameDomain(
        string target,
        string nodeType,
        string edgeType
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        Exception? initialization = null;
        IReadOnlyCollection<GraphSchemaIntegrityObligation>? obligations = null;

        // Act
        var creation = await Record.ExceptionAsync(async () =>
        {
            await using var database = await _fixture.CreateDatabaseAsync(
                target,
                model => Configure(model, nodeType, edgeType),
                hostFilters: false,
                accessRuleFilter: false,
                cancellationToken: cancellationToken);

            await using var context = database.CreateContext();
            obligations = GraphBinding
                .Create(context, typeof(FamilyGraph))
                .Descriptor
                .IntegrityObligations;

            await context.Database.ExecuteSqlRawAsync(
                "INSERT INTO `FamilyNodes` (`Id`,`Code`) VALUES (1,1.25),(2,2.5)",
                cancellationToken);

            await context.Database.ExecuteSqlRawAsync(
                "INSERT INTO `FamilyEdges` (`Id`,`From`,`To`) VALUES (1,1.25,2.5)",
                cancellationToken);

            await using var transaction = await context.Database.BeginTransactionAsync(
                IsolationLevel.RepeatableRead,
                cancellationToken);

            initialization = await Record.ExceptionAsync(() => context
                .Graph<FamilyGraph>()
                .InGraph(7L)
                .Structural()
                .Maintenance()
                .InitializePrivateProofsAsync(cancellationToken));
        });

        // Assert
        if (edgeType.StartsWith("decimal", StringComparison.Ordinal))
        {
            Assert.Null(creation);
            Assert.Null(initialization);
            Assert.Equal(
                nodeType != edgeType,
                obligations!.Contains(GraphSchemaIntegrityObligation.NativeRelationshipIntegrity));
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
        string edgeType
    )
    {
        var node = model
            .Entity<FamilyNode>()
            .ToTable("FamilyNodes")
            .UseStorageEngine("InnoDB");

        node.HasKey(row => row.Id);
        node
            .Property(row => row.Id)
            .ValueGeneratedNever();

        node
            .Property(row => row.Code)
            .HasColumnType(nodeType);

        var edge = model
            .Entity<FamilyEdge>()
            .ToTable("FamilyEdges")
            .UseStorageEngine("InnoDB");

        edge.HasKey(row => row.Id);
        edge
            .Property(row => row.Id)
            .ValueGeneratedNever();

        edge
            .Property(row => row.From)
            .HasColumnType(edgeType);

        edge
            .Property(row => row.To)
            .HasColumnType(edgeType);

        model.HasGraph<FamilyGraph>(graph =>
        {
            graph
                .HasIdentity("address.family")
                .IsDirected()
                .FixedInstance(7L)
                .PrivateInstanceProofs(proof => proof
                    .Version()
                    .Incarnation()
                    .ToTable("FamilyInstanceProofs"));

            graph.Nodes<FamilyNode>(source => source.HasNodeKey(row => row.Code));
            graph.Edges<FamilyEdge>(source => source
                .HasSource(row => row.From)
                .HasTarget(row => row.To)
                .PrivateProofs(proof => proof
                    .Version()
                    .Incarnation()
                    .ToTable("FamilyEdgeProofs")));
        });
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class FamilyGraph : GraphAccess<long, decimal>;

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class FamilyNode
    {
        public long Id { get; set; }
        public decimal Code { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class FamilyEdge
    {
        public long Id { get; set; }
        public decimal From { get; set; }
        public decimal To { get; set; }
    }
}
