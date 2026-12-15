namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphAdjacencyComparisonTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Exercises complete family/value tuples, including same-name different-family endpoints.</summary>
    [Theory]
    [MemberData(nameof(CanonicalWriterSchedules))]
    public async Task AddEdgeAsync_CanonicalCompositeEndpointSignatures_KeepFamilyAndNativeNameComponents(
        string target,
        string layout,
        bool reverse
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            model => ConfigureCompositeSignature(model, layout),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await context.Database.OpenConnectionAsync(cancellationToken);
        await context.Database.ExecuteSqlRawAsync(
            "INSERT INTO `WidePhysicalInstances` (`Id`) VALUES (7)",
            cancellationToken);

        await context.Database.ExecuteSqlRawAsync(
            $$"""
            INSERT INTO `SignatureFamilyNodes` (`GraphId`,`Kind`,`Name`)
            VALUES (7,1,'r{{"\u00e9"}}sum{{"\u00e9"}} '),(7,2,'RESUME'),(7,1,'target')
            """,
            cancellationToken);

        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var graph = context
            .Graph<CompositeSignatureGraph>()
            .InGraph(7L);

        if (layout is "directed-pair-guard")
        {
            await graph.RebuildAsync(cancellationToken);
        }

        var first = new SignatureFamilyKey(1, "RESUME");
        var otherFamily = new SignatureFamilyKey(2, "r\u00e9sum\u00e9 ");
        var sameFamily = new SignatureFamilyKey(1, "target");

        // Act
        var added = await graph
            .Mutations()
            .AddEdgeAsync(
                reverse
                    ? otherFamily
                    : first,
                reverse
                    ? first
                    : otherFamily,
                cancellationToken);

        var duplicate = await graph
            .Mutations()
            .AddEdgeAsync(
                reverse
                    ? first
                    : otherFamily,
                reverse
                    ? otherFamily
                    : first,
                cancellationToken);

        var independent = await graph
            .Mutations()
            .AddEdgeAsync(first, sameFamily, cancellationToken);

        var self = await graph
            .Mutations()
            .AddEdgeAsync(first, new SignatureFamilyKey(1, "r\u00e9sum\u00e9 "), cancellationToken);

        var path = await graph
            .PathsBetween(first, otherFamily)
            .ShortestAsync(cancellationToken);

        var originals = await context
            .Set<SignatureFamilyOriginal>()
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        var arcTable = GraphModelMapping
            .Get(context.Model, typeof(CompositeSignatureGraph))
            .Adjacency
            ?.Tables
            .Single(table => table.Role is GraphAdjacencyTableRole.SimpleArc);

        var arcRows = arcTable is null
            ? 0L
            : await SignatureArcCountAsync(context, arcTable, cancellationToken);

        var indexes = await IndexesAsync(context, cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        // Assert
        Assert.Equal(GraphAddOutcome.Added, added.Outcome);
        Assert.Equal(GraphAddOutcome.AlreadyPresent, duplicate.Outcome);
        Assert.Equal(GraphAddOutcome.Added, independent.Outcome);
        Assert.Equal(GraphAddOutcome.Added, self.Outcome);
        Assert.Equal(3, originals.Count);
        var step = Assert.Single(
            Assert.IsType<GraphPath<long, SignatureFamilyKey, SimpleEdgeKey<SignatureFamilyKey>>>(path.Path));

        Assert.Equal((byte)1, step.From.Key.Kind);
        Assert.Equal((byte)2, step.To.Key.Kind);
        Assert.Equal(reverse, step.IsReversed);
        Assert.Equal(
            layout is "directed-pair-guard"
                ? 5L
                : 0L,
            arcRows);

        Assert.Equal(
            layout is "canonical-original",
            indexes.Any(index => index is
            {
                Unique: true,
                Table: "SignatureFamilyOriginals",
                Index: "UX_CompositeSignature",
            }));

        Assert.All(indexes, index => Assert.Null(index.PrefixLength));
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    private static async Task<long> SignatureArcCountAsync(
        NativeContext context,
        GraphAdjacencyTableDescriptor table,
        CancellationToken cancellationToken
    )
    {
        await using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = context.Database.CurrentTransaction!.GetDbTransaction();
        command.CommandText = $$"""
            SELECT COUNT(*)
            FROM `{{table.TableName.Replace("`", "``", StringComparison.Ordinal)}}`
            """;

        return Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken), CultureInfo.InvariantCulture);
    }

    private static void ConfigureCompositeSignature(
        ModelBuilder model,
        string layout
    )
    {
        var original = ConfigureSignatureRows(model);

        if (layout is "canonical-original")
        {
            ConfigureCanonicalSignatureColumns(original);
        }

        ConfigureCompositeGraph(model, layout);
    }

    private static EntityTypeBuilder<SignatureFamilyOriginal> ConfigureSignatureRows(
        ModelBuilder model
    )
    {
        model
            .Entity<WidePhysicalInstance>()
            .ToTable("WidePhysicalInstances")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<WidePhysicalInstance>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        var node = model
            .Entity<SignatureFamilyNode>()
            .ToTable("SignatureFamilyNodes")
            .UseStorageEngine("InnoDB");

        node.HasKey(row => new
        {
            row.GraphId,
            row.Kind,
            row.Name,
        });

        node
            .Property(row => row.Name)
            .HasMaxLength(160)
            .UseCollation("utf8mb4_unicode_ci");

        var original = model
            .Entity<SignatureFamilyOriginal>()
            .ToTable("SignatureFamilyOriginals")
            .UseStorageEngine("InnoDB");

        original.HasKey(row => row.Id);
        original
            .Property(row => row.FromName)
            .HasMaxLength(160)
            .UseCollation("utf8mb4_unicode_ci");

        original
            .Property(row => row.ToName)
            .HasMaxLength(160)
            .UseCollation("utf8mb4_unicode_ci");

        return original;
    }

    private static void ConfigureCanonicalSignatureColumns(
        EntityTypeBuilder<SignatureFamilyOriginal> original
    )
    {
        const string forward = """(`FromKind` < `ToKind` OR (`FromKind` = `ToKind` AND `FromName` <= `ToName`))""";

        // WHY: Order the complete native tuple. Independently sorting each component would merge
        // unrelated pairs whose family/name associations differ.
        original
            .Property<byte>("LowKind")
            .HasComputedColumnSql($$"""CASE WHEN {{forward}} THEN `FromKind` ELSE `ToKind` END""", stored: true);

        original
            .Property<string>("LowName")
            .HasMaxLength(160)
            .UseCollation("utf8mb4_unicode_ci")
            .HasComputedColumnSql(
                $$"""
                CASE WHEN {{forward}} THEN `FromName` ELSE `ToName` END
                """,
                stored: true);

        original
            .Property<byte>("HighKind")
            .HasComputedColumnSql($$"""CASE WHEN {{forward}} THEN `ToKind` ELSE `FromKind` END""", stored: true);

        original
            .Property<string>("HighName")
            .HasMaxLength(160)
            .UseCollation("utf8mb4_unicode_ci")
            .HasComputedColumnSql(
                $$"""
                CASE WHEN {{forward}} THEN `ToName` ELSE `FromName` END
                """,
                stored: true);

        original
            .HasIndex("GraphId", "LowKind", "LowName", "HighKind", "HighName")
            .IsUnique()
            .HasDatabaseName("UX_CompositeSignature");
    }

    private static void ConfigureCompositeGraph(
        ModelBuilder model,
        string layout
    )
    {
        var key = GraphKey.Components(
            (SignatureFamilyKey value) => new
            {
                value.Kind,
                value.Name,
            },
            parts => new SignatureFamilyKey(parts.Kind, parts.Name));

        model.HasGraph<CompositeSignatureGraph>(graph =>
        {
            graph
                .IsUndirected()
                .AllowSelfEdges();

            graph.Instances<WidePhysicalInstance>(source => source.HasGraphKey(row => row.Id));
            graph.Nodes<SignatureFamilyNode>(source => source
                .HasGraphKey(row => row.GraphId)
                .HasNodeKey(
                    key,
                    row => new
                    {
                        row.Kind,
                        row.Name,
                    }));

            graph.Edges<SignatureFamilyOriginal>(source => source
                .HasGraphKey(row => row.GraphId)
                .HasSource(
                    key,
                    row => new
                    {
                        Kind = row.FromKind,
                        Name = row.FromName,
                    })
                .HasTarget(
                    key,
                    row => new
                    {
                        Kind = row.ToKind,
                        Name = row.ToName,
                    }));

            if (layout is "directed-pair-guard")
            {
                graph.Adjacency(adjacency => adjacency.ToTables("CompositeSignaturePair"));
            }
        });
    }

    /// <summary>Retains family and native name as separate complete identity components.</summary>
    public readonly record struct SignatureFamilyKey(
        byte Kind,
        string Name
    );

    /// <summary>Supplies the same composite graph semantics to both physical protection representations.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class CompositeSignatureGraph : GraphAccess<long, SignatureFamilyKey>;

    /// <summary>Supplies two actual node families whose local names can compare equal.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class SignatureFamilyNode : INativeHostEntity
    {
        /// <summary>Gets or sets the Host graph coordinate.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the independently significant family component.</summary>
        public byte Kind { get; set; }

        /// <summary>Gets or sets the complete native name component.</summary>
        public string Name { get; set; } = "";
    }

    /// <summary>Supplies an original with full composite endpoint associations.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class SignatureFamilyOriginal : INativeHostEntity
    {
        /// <summary>Gets or sets the generated physical original locator.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the Host graph coordinate.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the stored source family.</summary>
        public byte FromKind { get; set; }

        /// <summary>Gets or sets the stored source name.</summary>
        public string FromName { get; set; } = "";

        /// <summary>Gets or sets the stored target family.</summary>
        public byte ToKind { get; set; }

        /// <summary>Gets or sets the stored target name.</summary>
        public string ToName { get; set; } = "";
    }
}
