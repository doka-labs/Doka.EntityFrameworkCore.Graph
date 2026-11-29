namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Checks copied native facets against installed columns and native foreign-key acceptance.</summary>
public sealed class GraphNativeCollationFactsTests
{
    private readonly GraphDatabaseFixture _servers;

    public GraphNativeCollationFactsTests(
        GraphDatabaseFixture servers
    )
    {
        _servers = servers;
    }

    /// <summary>Enumerates all actual reference layouts in simple and named mode.</summary>
    public static TheoryData<string, string, bool> Layouts
    {
        get
        {
            var cases = new TheoryData<string, string, bool>();
            var targets = MariaDbTarget.Selected();

            // WHY: Preserve the selected native target list order when generating the fixture cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                foreach (var layout in new[] { "native", "nodes", "originals", "both" })
                {
                    cases.Add(targets[index].Alias, layout, false);
                    cases.Add(targets[index].Alias, layout, true);
                }
            }

            return cases;
        }
    }

    /// <summary>Enumerates explicit character controls without changing the normal binary Guid fixture.</summary>
    public static TheoryData<string, string> CharacterControls
    {
        get
        {
            var cases = new TheoryData<string, string>();
            var targets = MariaDbTarget.Selected();

            // WHY: Preserve the selected native target list order when generating the fixture cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                cases.Add(targets[index].Alias, "guid-char");
                cases.Add(targets[index].Alias, "enum");
                cases.Add(targets[index].Alias, "set");
            }

            return cases;
        }
    }

    /// <summary>Enumerates real column and table override fixtures under the normal Unicode model default.</summary>
    public static TheoryData<string, string> FacetOverrides
    {
        get
        {
            var cases = new TheoryData<string, string>();
            var targets = MariaDbTarget.Selected();

            // WHY: Preserve the selected native target list order when generating the fixture cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                cases.Add(targets[index].Alias, "column");
                cases.Add(targets[index].Alias, "table");
                cases.Add(targets[index].Alias, "table-only");
            }

            return cases;
        }
    }

    /// <summary>Requires default binary Guid witnesses and Unicode columns to coexist with real FKs.</summary>
    [Theory]
    [MemberData(nameof(Layouts))]
    public async Task CaptureColumnsAsync_DefaultBinaryGuidWitnesses_PreserveNativeFkAndCharacterFacets(
        string target,
        string layout,
        bool named
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var columns = new List<NativeColumn>();

        // Act
        var failure = await Record.ExceptionAsync(() => CaptureColumnsAsync(
            target,
            layout,
            named,
            columns,
            cancellationToken));

        // Assert
        Assert.Null(failure);
        Assert.NotEmpty(columns);
        Assert.Contains(columns, column => column.Type == "binary");
        Assert.Contains(columns, column => column.Type == "bigint");
        Assert.Contains(columns, column => column.Type == "varchar");
        Assert.All(
            columns.Where(column => column.Type is "binary"
                or "varbinary"
                or "bigint"
                or "int"
                or "tinyint"
                or "blob"
                or "longblob"),
            column =>
            {
                Assert.Null(column.Charset);
                Assert.Null(column.Collation);
            });

        Assert.All(
            columns.Where(column => column.Type == "varchar"),
            column =>
            {
                Assert.Equal("utf8mb4", column.Charset);
                Assert.Equal("utf8mb4_unicode_ci", column.Collation);
            });
    }

    /// <summary>Preserves actual character Guid storage and independently declared finite collations.</summary>
    [Theory]
    [MemberData(nameof(CharacterControls))]
    public async Task CaptureColumnsAsync_CharacterGuidAndDeclaredFiniteDomains_PreserveTheirNativeComparison(
        string target,
        string mode
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var finiteType = mode switch
        {
            "enum" => "enum('A','B') CHARACTER SET utf8mb4 COLLATE utf8mb4_bin",
            "set" => "set('A','B') CHARACTER SET utf8mb4 COLLATE utf8mb4_bin",
            _ => null,
        };

        var columns = new List<NativeColumn>();

        // Act
        var failure = await Record.ExceptionAsync(() => CaptureColumnsAsync(
            target,
            "both",
            false,
            columns,
            cancellationToken,
            characterGuid: true,
            finiteType: finiteType));

        // Assert
        Assert.Null(failure);
        Assert.Contains(columns, column => column.Type == "char");
        Assert.All(
            columns.Where(column => column.Type == "char"),
            column =>
            {
                Assert.Equal("utf8mb4", column.Charset);
                Assert.Equal("utf8mb4_unicode_ci", column.Collation);
            });

        if (finiteType is not null)
        {
            Assert.Contains(columns, column => column.Type == mode);
            Assert.All(
                columns.Where(column => column.Type == mode),
                column =>
                {
                    Assert.Equal("utf8mb4", column.Charset);
                    Assert.Equal("utf8mb4_bin", column.Collation);
                });
        }
        else
        {
            Assert.Contains(columns, column => column.Type == "varchar");
            Assert.All(
                columns.Where(column => column.Type == "varchar"),
                column =>
                {
                    Assert.Equal("utf8mb4", column.Charset);
                    Assert.Equal("utf8mb4_unicode_ci", column.Collation);
                });
        }
    }

    /// <summary>Checks column overrides and explicit table charsets against actual native metadata.</summary>
    [Theory]
    [MemberData(nameof(FacetOverrides))]
    public async Task CreateDatabaseAsync_MoreSpecificNativeCollation_PreservesQualifiedCharsetProvenance(
        string target,
        string mode
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        GraphNativePropertyFacts? captured = null;
        string? nativeCharset = null;
        string? nativeCollation = null;

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            await using var database = await _servers.CreateDatabaseAsync(
                target,
                model => Configure(model, "both", false, characterGuid: true, finiteType: null, facetOverride: mode),
                hostFilters: false,
                accessRuleFilter: false,
                cancellationToken: cancellationToken);

            await using var context = database.CreateContext();
            var descriptor = GraphModelMapping.Get(context.Model, typeof(SimpleFacetGraph));
            captured = descriptor.NativeFacts!.Properties.Single(fact => fact.EntityName == typeof(FacetNode).FullName
                && fact.PropertyName == nameof(FacetNode.Id));

            await context.Database.OpenConnectionAsync(cancellationToken);
            await using var command = context
                .Database
                .GetDbConnection()
                .CreateCommand();

            command.CommandText = """
            SELECT CHARACTER_SET_NAME, COLLATION_NAME
            FROM INFORMATION_SCHEMA.COLUMNS
            WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = 'FacetNodes' AND COLUMN_NAME = 'Id'
            """;

            await using var reader = await command.ExecuteReaderAsync(cancellationToken);

            if (await reader.ReadAsync(cancellationToken))
            {
                nativeCharset = reader.GetString(0);
                nativeCollation = reader.GetString(1);
            }
        });

        // Assert
        Assert.Null(failure);
        Assert.NotNull(captured);
        Assert.Equal("ascii", nativeCharset);
        Assert.Equal("ascii_bin", nativeCollation);
        Assert.Equal(nativeCollation, captured.Collation);
        Assert.Equal(
            mode is "table"
                ? nativeCharset
                : null,
            captured.CharacterSet?.Value);
    }

    private async Task CaptureColumnsAsync(
        string target,
        string layout,
        bool named,
        List<NativeColumn> columns,
        CancellationToken cancellationToken,
        bool characterGuid = false,
        string? finiteType = null
    )
    {
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            model => Configure(model, layout, named, characterGuid, finiteType),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        var access = named
            ? typeof(NamedFacetGraph)
            : typeof(SimpleFacetGraph);

        var descriptor = GraphModelMapping.Get(context.Model, access);
        var tables = string.Join(", ", descriptor.Adjacency!.Tables.Select(table => $$"""'{{table.TableName}}'"""));
        await context.Database.OpenConnectionAsync(cancellationToken);
        await using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.CommandText = $$"""
            SELECT TABLE_NAME, COLUMN_NAME, DATA_TYPE, CHARACTER_SET_NAME, COLLATION_NAME
            FROM INFORMATION_SCHEMA.COLUMNS
            WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME IN ({{tables}})
            ORDER BY TABLE_NAME, ORDINAL_POSITION
            """;

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);

        while (await reader.ReadAsync(cancellationToken))
        {
            columns.Add(
                new NativeColumn(
                    reader.GetString(0),
                    reader.GetString(1),
                    reader.GetString(2),
                    reader.IsDBNull(3)
                        ? null
                        : reader.GetString(3),
                    reader.IsDBNull(4)
                        ? null
                        : reader.GetString(4)));
        }
    }

    private static void Configure(
        ModelBuilder model,
        string layout,
        bool named,
        bool characterGuid,
        string? finiteType,
        string? facetOverride = null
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

        if (facetOverride is "column")
        {
            model
                .Entity<FacetNode>()
                .Property(row => row.Id)
                .UseCollation("ascii_bin");

            model
                .Entity<FacetOriginal>()
                .Property(row => row.From)
                .UseCollation("ascii_bin");

            model
                .Entity<FacetOriginal>()
                .Property(row => row.To)
                .UseCollation("ascii_bin");
        }
        else if (facetOverride is "table" or "table-only")
        {
            model
                .Entity<FacetNode>()
                .HasAnnotation(RelationalAnnotationNames.Collation, "ascii_bin");

            model
                .Entity<FacetOriginal>()
                .HasAnnotation(RelationalAnnotationNames.Collation, "ascii_bin");

            if (facetOverride is "table")
            {
                model
                    .Entity<FacetNode>()
                    .HasCharSet("ascii");

                model
                    .Entity<FacetOriginal>()
                    .HasCharSet("ascii");
            }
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

    // WHY: These positions mirror the probe's SQL projection; removing them changes the native query.
    // ReSharper disable NotAccessedPositionalProperty.Local
    private readonly record struct NativeColumn(
        string Table,
        string Column,
        string Type,
        string? Charset,
        string? Collation
    );

    // ReSharper restore NotAccessedPositionalProperty.Local

    /// <summary>Declares a simple native-facet graph.</summary>
    public sealed class SimpleFacetGraph : GraphAccess<long, string>;

    /// <summary>Declares a named native-facet graph.</summary>
    public sealed class NamedFacetGraph : GraphAccess<long, string, Guid>;

    /// <summary>Owns the graph identity.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class FacetScope
    {
        /// <summary>Gets or sets the graph identity.</summary>
        public long Id { get; set; }
    }

    /// <summary>Separates canonical text identity from the default physical Guid locator.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class FacetNode
    {
        /// <summary>Gets or sets the actual default-format Guid locator.</summary>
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
