namespace Doka.EntityFrameworkCore.Graph.Tests;

/// <summary>Checks native character affinity independently of model and provider CLR types.</summary>
public sealed partial class GraphNativeCollationFactsTests
{
    private static void AssertCopiedFacets(
        IProperty property,
        GraphNativePropertyFacts expected
    )
    {
        var declaration = property.FindAnnotation(RelationalAnnotationNames.ColumnType)
                ?.Value as string
            ?? property.GetRelationalTypeMapping()
                .StoreType;

        var finite = MySqlGraphFiniteTextFacetReader.TryRead(declaration.AsSpan(), out var facets);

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
            var expected = descriptor.NativeFacts!.Properties.Single(fact
                => fact.EntityName == principal.DeclaringType.Name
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
        ConfigureFacetTables(model);
        ConfigureFacetColumns(model, characterGuid, finiteType);

        if (named)
        {
            model.HasGraph<NamedFacetGraph>(graph => Declare(graph, layout, named));
        }
        else
        {
            model.HasGraph<SimpleFacetGraph>(graph => Declare(graph, layout, named));
        }
    }

    private static void ConfigureFacetTables(
        ModelBuilder model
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
    }

    private static void ConfigureFacetColumns(
        ModelBuilder model,
        bool characterGuid,
        string? finiteType
    )
    {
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
