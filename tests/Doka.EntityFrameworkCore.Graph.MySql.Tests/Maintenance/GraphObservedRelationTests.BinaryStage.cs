namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphObservedRelationTests
{
    /// <summary>Validates an actual edge proof through the staged principal lookup in both directions.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ValidateAsync_ObservedBinaryStage_ResolvesPrincipalIdentityWithoutGuidConversion(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            ConfigureBinaryStage,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        await SeedBinaryNodesAsync(context, cancellationToken);
        await context.Database.ExecuteSqlRawAsync(
            "INSERT INTO StageEdges (Id, StartId, EndId) VALUES (10, 2, 1)",
            cancellationToken);

        var maintenance = context
            .Graph<BinaryStageGraph>()
            .InGraph(7L)
            .Structural()
            .Maintenance();

        await maintenance.InitializePrivateProofsAsync(cancellationToken);
        using var observation = database.Probe.Observe();

        // Act
        var report = await maintenance.ValidateAsync(
            new GraphValidationOptions { Areas = GraphValidationAreas.VersionProofs },
            cancellationToken);

        // Assert
        Assert.Equal(GraphValidationAreas.VersionProofs, report.ValidatedAreas);
        Assert.True(report.IsValid);
        Assert.Contains(
            database.Probe.Commands,
            command => command.Sql.StartsWith("CREATE TEMPORARY TABLE", StringComparison.OrdinalIgnoreCase));

        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Reads the copied canonical node key from a real temporary relation through the native cursor.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ReadAsync_ObservedBinaryStage_PreservesByteOrderAndTrailingZeros(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            ConfigureBinaryStage,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        await SeedBinaryNodesAsync(context, cancellationToken);

        var binding = GraphBinding.Create(context, typeof(BinaryStageGraph));
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        var edge = binding.Descriptor.Sources.Single(candidate => candidate.Kind is GraphSourceKind.Edge);
        var proof = GraphPrivateProofSchema.Bind(binding.Descriptor, edge);
        using var scope = await MySqlGraphWriteProtection.InspectAsync(
            frame,
            binding,
            7L,
            GraphPrivateProofSchema.RequiredSources(binding.Descriptor),
            null,
            cancellationToken,
            [proof]);

        // WHY: Alternate-key references require canonical principal observations. A direct endpoint
        // read would bypass the copied-field schema and could pass even if the driver swapped bytes.
        await using var populations = new MySqlGraphObservedRelations(scope);
        var relation = await populations.GetAsync(scope.CanonicalPrincipal(edge, edge.SourceKey!), cancellationToken);
        var code = relation.Layout.Fields.Single(field => field.Origin.Name == nameof(BinaryStageNode.Code))
            .Origin;

        using var inputs = MySqlGraphObservedRelation.ObservedQueryInputs.FromRelation(relation);
        using var cursor = MySqlGraphObservedCursor.Open(relation, inputs, [code]);
        await using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        // Act
        using var page = await cursor.ReadAsync(3, cancellationToken)
            ?? throw new InvalidOperationException("The binary principal population was empty.");

        var first = MySqlGraphCommand.BindNativeParameter(
            command,
            page
                .ProviderOperand(0, code)
                .Parameter(code, "first"));

        var second = MySqlGraphCommand.BindNativeParameter(
            command,
            page
                .ProviderOperand(1, code)
                .Parameter(code, "second"));

        // Assert
        Assert.Equal(2, page.Count);
        Assert.Equal(Convert.FromHexString("0123456789ABCDEF1234567800000000"), Assert.IsType<byte[]>(first.Value));
        Assert.Equal(Convert.FromHexString("0123456789ABCDEF1234567800000100"), Assert.IsType<byte[]>(second.Value));
    }

    private static Task<int> SeedBinaryNodesAsync(
        NativeContext context,
        CancellationToken cancellationToken
    ) => context.Database.ExecuteSqlRawAsync(
        """
        INSERT INTO StageNodes (Id, Code) VALUES
            (1, X'0123456789ABCDEF1234567800000000'),
            (2, X'0123456789ABCDEF1234567800000100')
        """,
        cancellationToken);

    private static void ConfigureBinaryStage(
        ModelBuilder model
    )
    {
        var node = model
            .Entity<BinaryStageNode>()
            .ToTable("StageNodes")
            .UseStorageEngine("InnoDB");

        node.HasKey(row => row.Id);
        node
            .Property(row => row.Code)
            .HasColumnType("binary(16)")
            .HasMaxLength(16);

        var edge = model
            .Entity<BinaryStageEdge>()
            .ToTable("StageEdges")
            .UseStorageEngine("InnoDB");

        edge.HasKey(row => row.Id);
        edge
            .HasOne(row => row.From)
            .WithMany()
            .HasForeignKey(row => row.StartId)
            .OnDelete(DeleteBehavior.Restrict);

        edge
            .HasOne(row => row.To)
            .WithMany()
            .HasForeignKey(row => row.EndId)
            .OnDelete(DeleteBehavior.Restrict);

        model.HasGraph<BinaryStageGraph>(graph =>
        {
            graph
                .IsUndirected()
                .FixedInstance(7L);

            graph.Nodes<BinaryStageNode>(source => source.HasNodeKey(row => row.Code));
            graph.Edges<BinaryStageEdge>(source => source
                .HasSourceReference(row => row.From)
                .HasTargetReference(row => row.To)
                .PrivateProofs(proof => proof
                    .Version()
                    .ToTable("StageProofs")));
        });
    }

    /// <summary>Resolves integral endpoint references to binary canonical identities.</summary>
    private sealed class BinaryStageGraph : GraphAccess<long, byte[]>;

    /// <summary>Holds the canonical bytes and physical locator.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class BinaryStageNode : INativeHostEntity
    {
        /// <summary>Gets or sets the physical principal identity.</summary>
        public int Id { get; set; }

        /// <summary>Gets or sets the canonical sixteen-byte identity.</summary>
        public byte[] Code { get; set; } = [];
    }

    /// <summary>Uses the physical locator for both references.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class BinaryStageEdge : INativeHostEntity
    {
        /// <summary>Gets or sets the physical edge locator.</summary>
        public int Id { get; set; }

        /// <summary>Gets or sets the source principal locator.</summary>
        public int StartId { get; set; }

        /// <summary>Gets or sets the target principal locator.</summary>
        public int EndId { get; set; }

        /// <summary>Gets or sets the source navigation used for canonical resolution.</summary>
        public BinaryStageNode From { get; set; } = null!;

        /// <summary>Gets or sets the target navigation used for canonical resolution.</summary>
        public BinaryStageNode To { get; set; } = null!;
    }
}
