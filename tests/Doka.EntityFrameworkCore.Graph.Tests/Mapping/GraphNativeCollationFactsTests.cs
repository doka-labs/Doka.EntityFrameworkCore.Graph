namespace Doka.EntityFrameworkCore.Graph.Tests;

/// <summary>Checks native character affinity independently of model and provider CLR types.</summary>
public sealed class GraphNativeCollationFactsTests
{
    /// <summary>Prevents copied noncharacter columns from acquiring an inherited Unicode collation.</summary>
    [Theory]
    [InlineData("native", false, false)]
    [InlineData("nodes", false, false)]
    [InlineData("originals", false, false)]
    [InlineData("both", false, false)]
    [InlineData("native", true, false)]
    [InlineData("nodes", true, false)]
    [InlineData("originals", true, false)]
    [InlineData("both", true, false)]
    [InlineData("native", false, true)]
    [InlineData("nodes", false, true)]
    [InlineData("originals", false, true)]
    [InlineData("both", false, true)]
    [InlineData("native", true, true)]
    [InlineData("nodes", true, true)]
    [InlineData("originals", true, true)]
    [InlineData("both", true, true)]
    public void Get_AdjacencyColumns_PreserveActualPhysicalCharacterAffinity(
        string layout,
        bool named,
        bool characterGuid
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => Configure(model, layout, named, characterGuid));

        // Act
        var access = named
            ? typeof(NamedFacetGraph)
            : typeof(SimpleFacetGraph);

        var descriptor = GraphModelMapping.Get(context.Model, access);
        var design = context.GetService<IDesignTimeModel>()
            .Model;

        var entities = descriptor.Adjacency!
            .Tables
            .Select(table => design.FindEntityType(table.EntityName)!)
            .ToArray();

        var pairs = CopiedPairs(descriptor, design);
        var operational = entities
            .SelectMany(entity => entity.GetProperties())
            .Where(property =>
                property.FindAnnotation(GraphAdjacencyDescriptor.OperationalAnnotationName)
                    ?.Value is true)
            .ToArray();

        var host = design.FindEntityType(typeof(FacetNode))!.FindProperty(nameof(FacetNode.StorageId))!;

        // Assert
        Assert.NotEmpty(pairs);
        Assert.Contains(pairs, pair => pair.Expected.Collation is null);
        Assert.Contains(pairs, pair => pair.Expected.Collation is "utf8mb4_unicode_ci");
        Assert.All(pairs, pair => AssertCopiedFacets(pair.Property, pair.Expected));
        Assert.All(operational, property => Assert.Null(property.GetCollation()));
        Assert.Equal(
            characterGuid
                ? "char(36)"
                : "binary(16)",
            host.GetColumnType());

        Assert.Equal("utf8mb4_unicode_ci", design.GetCollation());
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>Preserves a qualified finite collation that differs from the model default.</summary>
    [Theory]
    [InlineData("enum")]
    [InlineData("set")]
    public void Get_CopiedFiniteColumns_PreserveTheirDeclaredNativeBinaryCollation(
        string mode
    )
    {
        // Arrange
        var finiteType = mode is "enum"
            ? "enum('A','B') CHARACTER SET utf8mb4 COLLATE utf8mb4_bin"
            : "set('A','B') CHARACTER SET utf8mb4 COLLATE utf8mb4_bin";

        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model =>
            Configure(model, "both", false, characterGuid: true, finiteType: finiteType));

        // Act
        var descriptor = GraphModelMapping.Get(context.Model, typeof(SimpleFacetGraph));
        var design = context.GetService<IDesignTimeModel>()
            .Model;

        var pairs = CopiedPairs(descriptor, design);
        var expected = descriptor.NativeFacts!.Properties.Single(fact => fact.EntityName == typeof(FacetNode).FullName
            && fact.PropertyName == nameof(FacetNode.Id));

        // Assert
        Assert.Equal("utf8mb4_bin", expected.Collation);
        Assert.Equal("utf8mb4", expected.CharacterSet!.Value);
        Assert.Contains(pairs, pair => pair.Expected.Collation is "utf8mb4_bin");
        Assert.Contains(pairs, pair => pair.Expected.Collation is "utf8mb4_unicode_ci");
        Assert.All(pairs, pair => AssertCopiedFacets(pair.Property, pair.Expected));
        Assert.Equal("utf8mb4_unicode_ci", design.GetCollation());
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>Preserves the existing captured facet authority for character and noncharacter mappings.</summary>
    [Theory]
    [InlineData("guid-binary", false)]
    [InlineData("guid-char", true)]
    [InlineData("string-binary", false)]
    [InlineData("string-char", true)]
    [InlineData("enum", true)]
    [InlineData("set", true)]
    [InlineData("integer", false)]
    [InlineData("datetime", false)]
    public void GetService_CapturedNativeFacets_FollowTheStoreMappingInsteadOfTheClrType(
        string mode,
        bool character
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model =>
        {
            MappingDefinitions.ConfigureBasic(model);
            model
                .HasCharSet("utf8mb4")
                .UseCollation("utf8mb4_unicode_ci");

            switch (mode)
            {
                case "guid-binary":
                    model
                        .Entity<BasicScope>()
                        .Property<Guid>("Facet")
                        .HasColumnType("binary(16)");

                    break;
                case "guid-char":
                    model
                        .Entity<BasicScope>()
                        .Property<Guid>("Facet")
                        .HasColumnType("char(36)");

                    break;
                case "string-binary":
                    model
                        .Entity<BasicScope>()
                        .Property<string>("Facet")
                        .HasColumnType("varbinary(64)")
                        .HasConversion(
                            new ValueConverter<string, byte[]>(
                                value => Encoding.UTF8.GetBytes(value),
                                value => Encoding.UTF8.GetString(value)));

                    break;
                case "string-char":
                    model
                        .Entity<BasicScope>()
                        .Property<string>("Facet")
                        .HasColumnType("varchar(64)");

                    break;
                case "enum":
                    model
                        .Entity<BasicScope>()
                        .Property<string>("Facet")
                        .HasColumnType("enum('A','B')");

                    break;
                case "set":
                    model
                        .Entity<BasicScope>()
                        .Property<string>("Facet")
                        .HasColumnType("set('A','B')");

                    break;
                case "integer":
                    model
                        .Entity<BasicScope>()
                        .Property<int>("Facet")
                        .HasColumnType("int");

                    break;
                case "datetime":
                    model
                        .Entity<BasicScope>()
                        .Property<DateTime>("Facet")
                        .HasColumnType("datetime(6)");

                    break;
            }
        });

        // Act
        var design = context.GetService<IDesignTimeModel>()
            .Model;

        var property = (IConventionProperty)design.FindEntityType(typeof(BasicScope))!.FindProperty("Facet")!;
        var policy = context
            .GetService<IEnumerable<IGraphProviderModelPolicy>>()
            .Single();

        var facts = policy.CaptureFixedAddress(property);

        // Assert
        Assert.Equal(
            character
                ? "utf8mb4_unicode_ci"
                : null,
            facts.Collation);

        Assert.Equal(
            character
                ? "utf8mb4"
                : null,
            facts.CharacterSet?.Value);

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>Retains explicit charset intent without inventing an inherited charset for an override.</summary>
    [Theory]
    [InlineData("column", null)]
    [InlineData("column-explicit", "ascii")]
    [InlineData("column-conflict", "utf8mb4")]
    [InlineData("table", null)]
    [InlineData("table-explicit", "ascii")]
    [InlineData("table-conflict", "utf8mb4")]
    public void CaptureFixedAddress_MoreSpecificCollations_DoNotClaimAnUnqualifiedInheritedCharset(
        string mode,
        string? expectedCharset
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(MappingDefinitions.ConfigureBasic);
        var model = new ModelBuilder(
            context
                .GetService<IConventionSetBuilder>()
                .CreateConventionSet());

        model
            .HasCharSet("utf8mb4")
            .UseCollation("utf8mb4_unicode_ci");

        var entity = model
            .Entity<FacetScope>()
            .ToTable("FacetProvenance")
            .UseStorageEngine("InnoDB");

        entity.HasKey(row => row.Id);
        var column = entity
            .Property<string>("Facet")
            .HasColumnType("varchar(64)");

        if (mode.StartsWith("column", StringComparison.Ordinal))
        {
            column.UseCollation("ascii_bin");

            if (expectedCharset is not null)
            {
                column.HasAnnotation("Doka:MySql:CharSet", expectedCharset);
            }
        }
        else
        {
            entity.HasAnnotation(RelationalAnnotationNames.Collation, "ascii_bin");

            if (expectedCharset is not null)
            {
                entity.HasCharSet(expectedCharset);
            }
        }

        var property = (IConventionProperty)model.Model.FindEntityType(typeof(FacetScope))!.FindProperty("Facet")!;
        var policy = context
            .GetService<IEnumerable<IGraphProviderModelPolicy>>()
            .Single();

        // Act
        var captured = policy.CaptureFixedAddress(property);

        // Assert
        Assert.Equal("ascii_bin", captured.Collation);
        Assert.Equal(expectedCharset, captured.CharacterSet?.Value);
        Assert.Equal(
            expectedCharset,
            mode.StartsWith("column", StringComparison.Ordinal)
                ? property.FindAnnotation("Doka:MySql:CharSet")
                    ?.Value
                : property.DeclaringType.FindAnnotation("Doka:MySql:CharSet")
                    ?.Value);

        Assert.Equal("utf8mb4_unicode_ci", model.Model.GetCollation());
        Assert.Equal("utf8mb4", model.Model.FindAnnotation("Doka:MySql:CharSet")!.Value);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>Rejects conflicting same-column declarations before replacing explicitly configured intent.</summary>
    [Fact]
    public void CaptureFixedAddress_ConflictingInlineAndMappedCharsets_CannotSilentlyReplaceTheExplicitColumnCharset()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(MappingDefinitions.ConfigureBasic);
        var model = new ModelBuilder(
            context
                .GetService<IConventionSetBuilder>()
                .CreateConventionSet());

        model
            .HasCharSet("utf8mb4")
            .UseCollation("utf8mb4_unicode_ci");

        model
            .Entity<FacetScope>()
            .ToTable("FacetCharsetConflict")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<FacetScope>()
            .Property<string>("Facet")
            .HasColumnType("enum('A') CHARACTER SET ascii COLLATE ascii_bin")
            .HasAnnotation("Doka:MySql:CharSet", "utf8mb4");

        var property = (IConventionProperty)model.Model.FindEntityType(typeof(FacetScope))!.FindProperty("Facet")!;
        var policy = context
            .GetService<IEnumerable<IGraphProviderModelPolicy>>()
            .Single();

        // Act
        var failure = Record.Exception(() => policy.CaptureFixedAddress(property));

        // Assert
        Assert.Equal(
            GraphMappingFailureReason.NativeFacetUnsupported,
            Assert.IsType<GraphMappingException>(failure)
                .Reason);

        Assert.Equal("utf8mb4", property.FindAnnotation("Doka:MySql:CharSet")!.Value);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    private static void AssertCopiedFacets(
        IProperty property,
        GraphNativePropertyFacts expected
    )
    {
        var declaration = property.FindAnnotation(RelationalAnnotationNames.ColumnType)
                ?.Value as string
            ?? property.GetRelationalTypeMapping()
                .StoreType;

        var finite = MySqlGraphFiniteTextFacetReader.TryRead(
            declaration.AsSpan(),
            out var facets);

        Assert.Equal(expected.ColumnType, declaration);

        if (finite && facets.DeclaredCollation is { } collation)
        {
            Assert.Equal(expected.Collation, collation);
            Assert.Null(property.GetCollation());
        }
        else
        {
            Assert.Equal(expected.Collation, property.GetCollation());
        }

        if (finite && facets.DeclaredCharacterSet is { } charset)
        {
            Assert.Equal(expected.CharacterSet?.Value, charset);
            Assert.Null(property.FindAnnotation("Doka:MySql:CharSet"));
        }
        else
        {
            Assert.Equal(
                expected.CharacterSet?.Value,
                property.FindAnnotation("Doka:MySql:CharSet")
                    ?.Value);
        }
    }

    private static (IProperty Property, GraphNativePropertyFacts Expected)[] CopiedPairs(
        GraphModelDescriptor descriptor,
        IModel design
    ) => descriptor.Adjacency!
        .Tables
        .SelectMany(table => design.FindEntityType(table.EntityName)!.GetForeignKeys())
        .Where(key => key.PrincipalEntityType.FindAnnotation(GraphAdjacencyDescriptor.AnnotationName) is null)
        .SelectMany(key => key.Properties.Select((property, index) =>
        {
            var principal = key.PrincipalKey.Properties[index];
            var expected = descriptor.NativeFacts!.Properties.Single(fact =>
                fact.EntityName == principal.DeclaringType.Name
                && fact.PropertyName == principal.Name
                && fact.TableName == key.PrincipalEntityType.GetTableName());

            return (Property: property, Expected: expected);
        }))
        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        .ToArray();

    private static void Configure(
        ModelBuilder model,
        string layout,
        bool named,
        bool characterGuid,
        string? finiteType = null
    )
    {
        model
            .HasCharSet("utf8mb4")
            .UseCollation("utf8mb4_unicode_ci");

        model
            .Entity<FacetScope>()
            .ToTable("FacetGraphs")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<FacetScope>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<FacetNode>()
            .ToTable("FacetNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<FacetNode>()
            .Property(row => row.StorageId)
            .ValueGeneratedNever();

        model
            .Entity<FacetNode>()
            .Property(row => row.Id)
            .IsRequired()
            .HasMaxLength(64);

        model
            .Entity<FacetOriginal>()
            .ToTable("FacetOriginals")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<FacetOriginal>()
            .Property(row => row.StorageId)
            .ValueGeneratedNever();

        model
            .Entity<FacetOriginal>()
            .Property(row => row.From)
            .IsRequired()
            .HasMaxLength(64);

        model
            .Entity<FacetOriginal>()
            .Property(row => row.To)
            .IsRequired()
            .HasMaxLength(64);

        model
            .Entity<FacetOriginal>()
            .Property(row => row.Kind)
            .HasConversion<byte>();

        if (finiteType is not null)
        {
            var length = finiteType.StartsWith("enum(", StringComparison.Ordinal)
                ? 1
                : 3;

            model
                .Entity<FacetNode>()
                .Property(row => row.Id)
                .HasColumnType(finiteType)
                .HasMaxLength(length);

            model
                .Entity<FacetOriginal>()
                .Property(row => row.From)
                .HasColumnType(finiteType)
                .HasMaxLength(length);

            model
                .Entity<FacetOriginal>()
                .Property(row => row.To)
                .HasColumnType(finiteType)
                .HasMaxLength(length);
        }

        if (characterGuid)
        {
            model
                .Entity<FacetNode>()
                .Property(row => row.StorageId)
                .HasColumnType("char(36)");

            model
                .Entity<FacetOriginal>()
                .Property(row => row.StorageId)
                .HasColumnType("char(36)");
        }

        if (named)
        {
            model.HasGraph<NamedFacetGraph>(graph => Declare(graph, layout, named));
        }
        else
        {
            model.HasGraph<SimpleFacetGraph>(graph => Declare(graph, layout, named));
        }
    }

    private static void Declare<TGraph>(
        GraphModelBuilder<TGraph> graph,
        string layout,
        bool named
    )
        where TGraph : GraphAccess
    {
        graph
            .IsMixed()
            .AllowSelfEdges();

        if (named)
        {
            graph.IsMultigraph();
        }

        graph.Instances<FacetScope>(source => source.HasGraphKey(row => row.Id));
        graph.Nodes<FacetNode>(source => source
            .HasGraphKey(row => row.GraphId)
            .HasNodeKey(row => row.Id));

        graph.Edges<FacetOriginal>(source =>
        {
            source
                .HasGraphKey(row => row.GraphId)
                .HasSource(row => row.From)
                .HasTarget(row => row.To)
                .HasKind(row => row.Kind);

            if (named)
            {
                source.HasEdgeKey(row => row.StorageId);
            }
        });

        graph.Adjacency(storage =>
        {
            storage.ToTables("Facet_");

            if (layout is "nodes" or "both")
            {
                storage.CompactNodeReferences();
            }

            if (layout is "originals" or "both")
            {
                storage.CompactOriginalReferences();
            }
        });
    }

    /// <summary>Declares a simple native-facet graph.</summary>
    public sealed class SimpleFacetGraph : GraphAccess<long, string> { }

    /// <summary>Declares a named native-facet graph.</summary>
    public sealed class NamedFacetGraph : GraphAccess<long, string, Guid> { }

    /// <summary>Owns the graph identity.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class FacetScope
    {
        /// <summary>Gets or sets the graph identity.</summary>
        public long Id { get; set; }
    }

    /// <summary>Separates canonical text identity from its physical Guid locator.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class FacetNode
    {
        /// <summary>Gets or sets the actual Guid locator.</summary>
        public Guid StorageId { get; set; }

        /// <summary>Gets or sets the graph identity.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the canonical node identity.</summary>
        public string Id { get; set; } = string.Empty;
    }

    /// <summary>Supplies native original and endpoint witnesses.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class FacetOriginal
    {
        /// <summary>Gets or sets the physical original identity.</summary>
        public Guid StorageId { get; set; }

        /// <summary>Gets or sets the graph identity.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the source node identity.</summary>
        public string From { get; set; } = string.Empty;

        /// <summary>Gets or sets the target node identity.</summary>
        public string To { get; set; } = string.Empty;

        /// <summary>Gets or sets the explicit structural orientation.</summary>
        public EdgeKind Kind { get; set; }
    }
}
