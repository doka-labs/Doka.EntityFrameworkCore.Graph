namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed class GraphAdjacencySchemaTests
{
    // WHY: These finite name/key inputs are only read or copied; reuse their arrays across cases.
    private static readonly string[] s_namesS0 = ["S0"];

    private static readonly string[] s_namesS0ActiveGenerationActiveShapeActiveProof =
    [
        "S0", "ActiveGeneration", "ActiveShape", "ActiveProof",
    ];

    private static readonly string[] s_namesS0Generation = ["S0", "Generation"];

    private static readonly string[] s_namesS0GenerationShapeDigestCoverageValidated =
    [
        "S0", "Generation", "ShapeDigest", "CoverageValidated",
    ];

    private static readonly string[] s_namesS0S1GenerationKindF0F1T0T1 =
    [
        "S0", "S1", "Generation", "Kind", "F0", "F1", "T0", "T1",
    ];

    private static readonly string[] s_namesS0S1GenerationKindFromNodeToNode =
    [
        "S0", "S1", "Generation", "Kind", "FromNode", "ToNode",
    ];

    private static readonly string[] s_namesS0S1GenerationL0 = ["S0", "S1", "Generation", "L0"];
    private static readonly string[] s_namesS0S1GenerationL0Kind = ["S0", "S1", "Generation", "L0", "Kind"];

    private static readonly string[] s_namesS0S1GenerationL0KindOrientation =
    [
        "S0", "S1", "Generation", "L0", "Kind", "Orientation",
    ];

    private static readonly string[] s_namesS0S1GenerationSource = ["S0", "S1", "Generation", "Source"];
    private static readonly string[] s_namesS0TargetGenerationTargetShape = ["S0", "TargetGeneration", "TargetShape"];
    private static readonly string[] s_namesScopeSlot = ["ScopeSlot"];
    private static readonly string[] s_namesTenantSourceIdStorageId = ["Tenant", "Source", "Id", "StorageId"];

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GetService_GeneratedCompactKeys_KeepUnsignedAllocationAndEveryOrdinaryConsumerHasAPositiveFence(
        bool multigraph
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model =>
        {
            if (multigraph)
            {
                MappingDefinitions.ConfigureScim(model);
                model.HasGraph<ScimGraph>(graph => graph.Adjacency(storage => storage
                    .ToTables("Positive")
                    .CompactNodeReferences()
                    .CompactOriginalReferences()));
            }
            else
            {
                GraphLiteralKeyComponentTests.Configure(
                    model,
                    adjacency: true,
                    compactNodes: true,
                    compactOriginals: true);
            }
        });

        // Act
        var design = context.GetService<IDesignTimeModel>()
            .Model;

        var type = multigraph
            ? typeof(ScimGraph)
            : typeof(GraphLiteralKeyComponentTests.LiteralGraph);

        var descriptor = GraphModelMapping.Get(design, type);
        var tables = descriptor.Adjacency!.Tables;
        var runtime = GraphModelMapping.Get(context.Model, type);
        using var document = JsonDocument.Parse(descriptor.StorageShape!.Document);
        var captured = ShapeStrings(document.RootElement)
            .ToHashSet(StringComparer.Ordinal);

        // Assert
        Assert.Contains(tables, table => table.Role is GraphAdjacencyTableRole.CompactNode);
        Assert.Contains(tables, table => table.Role is GraphAdjacencyTableRole.CompactOriginal);
        Assert.Equal(descriptor.StorageShape, runtime.StorageShape);

        // WHY: Validate the indexed descriptor tables against their matching EF metadata and check constraints.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < tables.Count; index++)
        {
            var table = tables[index];

            var metadata = design.FindEntityType(table.EntityName)!;
            var checks = metadata
                .GetCheckConstraints()
                .Select(check => check.Sql)
                .ToArray();

            if (table.Role is GraphAdjacencyTableRole.CompactNode or GraphAdjacencyTableRole.CompactOriginal)
            {
                var name = table.Role is GraphAdjacencyTableRole.CompactNode
                    ? "Node"
                    : "Original";

                var allocator = metadata.FindProperty(name)!;
                Assert.Equal(typeof(ulong), allocator.ClrType);
                Assert.Equal(ValueGenerated.OnAdd, allocator.ValueGenerated);
                Assert.Equal("bigint unsigned", allocator.GetColumnType());
                Assert.DoesNotContain(checks, sql => sql.Contains($$"""`{{name}}`""", StringComparison.Ordinal));
            }

            if (metadata.FindProperty("FromNode") is not null)
            {
                Assert.Contains(
                    checks,
                    sql => sql.Contains("`FromNode` > 0", StringComparison.Ordinal)
                        && sql.Contains("`ToNode` > 0", StringComparison.Ordinal));
            }

            if (table.Role is not GraphAdjacencyTableRole.CompactOriginal
                && metadata.FindProperty("Original") is not null)
            {
                Assert.Contains(checks, sql => sql.Contains("`Original` > 0", StringComparison.Ordinal));
            }

            Assert.All(checks, sql => Assert.Contains(sql, captured));
            Assert.Equal(
                checks.Order(StringComparer.Ordinal),
                runtime.Adjacency!
                    .Checks
                    .Single(group => group.EntityName == table.EntityName)
                    .Sql
                    .Order(StringComparer.Ordinal));
        }

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    private static IEnumerable<string> ShapeStrings(
        JsonElement element
    )
    {
        if (element.ValueKind is JsonValueKind.String)
        {
            yield return element.GetString()!;
        }
        else if (element.ValueKind is JsonValueKind.Array)
        {
            // WHY: Traverse nested JSON lazily so each string is yielded before advancing to the next item.
            // ReSharper disable once ForeachCanBePartlyConvertedToQueryUsingAnotherGetEnumerator
            foreach (var item in element.EnumerateArray())
            {
                foreach (var value in ShapeStrings(item))
                {
                    yield return value;
                }
            }
        }
    }

    [Fact]
    public void GraphAdjacencySchema_GraphRequiredFkPromotion_RemainsOwnedAfterItsCompleteSchemaIsSealed()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(MappingDefinitions.ConfigureBasic);
        var model = new ModelBuilder(
            context
                .GetService<IConventionSetBuilder>()
                .CreateConventionSet());

        MappingDefinitions.ConfigureBasic(model);
        model.HasGraph<BasicGraph>(graph => graph.Adjacency(storage => storage.ToTables("OwnedSource")));
        var convention = (IConventionModel)model.Model;
        GraphModelCompiler.Reconcile(
            convention,
            context
                .GetService<IEnumerable<IGraphProviderModelPolicy>>()
                .ToArray(),
            context.GetService<ITypeMappingSource>());

        var owned = GraphIndexOwnership
            .For(convention)
            .AdjacencyEntities
            .Single(item =>
                item.Role is GraphAdjacencyTableRole.Scope);

        // Act
        var unchanged = owned.IsUnchanged;

        // Assert
        Assert.Equal(ConfigurationSource.DataAnnotation, owned.Entity.GetConfigurationSource());
        Assert.True(owned.HasSnapshot);
        Assert.True(unchanged);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public void SharedTypeEntity_ExplicitHostRegistration_RevokesOwnershipEvenWithoutASchemaChange()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(MappingDefinitions.ConfigureBasic);
        var model = new ModelBuilder(
            context
                .GetService<IConventionSetBuilder>()
                .CreateConventionSet());

        MappingDefinitions.ConfigureBasic(model);
        model.HasGraph<BasicGraph>(graph => graph.Adjacency(storage => storage.ToTables("OwnedSource")));
        var convention = (IConventionModel)model.Model;
        GraphModelCompiler.Reconcile(
            convention,
            context
                .GetService<IEnumerable<IGraphProviderModelPolicy>>()
                .ToArray(),
            context.GetService<ITypeMappingSource>());

        var owned = GraphIndexOwnership
            .For(convention)
            .AdjacencyEntities
            .Single(item =>
                item.Role is GraphAdjacencyTableRole.Scope);

        var properties = owned
            .Entity
            .GetProperties()
            .Select(property => property.Name)
            .ToArray();

        var relationships = owned
            .Entity
            .GetForeignKeys()
            .ToArray();

        // Act
        model.SharedTypeEntity<Dictionary<string, object>>(owned.Entity.Name);
        var unchanged = owned.IsUnchanged;

        // Assert
        Assert.Equal(ConfigurationSource.Explicit, owned.Entity.GetConfigurationSource());
        Assert.False(unchanged);
        Assert.Equal(
            properties,
            owned
                .Entity
                .GetProperties()
                .Select(property => property.Name));

        Assert.Equal(relationships, owned.Entity.GetForeignKeys());
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Reconcile_Reconciliation_RetiresOnlyUnchangedTablesAndKeepsHostAdoptedRelationships(
        bool adopted
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(MappingDefinitions.ConfigureBasic);
        var model = new ModelBuilder(
            context
                .GetService<IConventionSetBuilder>()
                .CreateConventionSet());

        MappingDefinitions.ConfigureBasic(model);
        model.HasGraph<BasicGraph>(graph => graph.Adjacency(storage => storage.ToTables("OwnedAdj")));
        var policies = context
            .GetService<IEnumerable<IGraphProviderModelPolicy>>()
            .ToArray();

        var convention = (IConventionModel)model.Model;
        GraphModelCompiler.Reconcile(convention, policies, context.GetService<ITypeMappingSource>());
        GraphModelCompiler.Reconcile(convention, policies, context.GetService<ITypeMappingSource>());
        var headerName = GraphAdjacencyModelConvention.EntityName("basic", GraphAdjacencyTableRole.Scope);
        var header = convention.FindEntityType(headerName)!;
        var relationships = header
            .GetForeignKeys()
            .ToArray();

        if (adopted)
        {
            model
                .SharedTypeEntity<Dictionary<string, object>>(headerName)
                .Property<string>("HostCaption");
        }

        var declaration = GraphDeclarationStore
            .Get(model.Model)
            .Single()
            .Clone();

        declaration.Adjacency = null;
        GraphDeclarationStore.Set(model.Model, declaration);

        // Act
        GraphModelCompiler.Reconcile(convention, policies, context.GetService<ITypeMappingSource>());
        var retained = convention.FindEntityType(headerName);
        var remaining = convention
            .GetEntityTypes()
            .Where(entity =>
                entity
                    .GetTableName()
                    ?.StartsWith("OwnedAdj", StringComparison.Ordinal)
                == true)
            .ToArray();

        // Assert
        Assert.Equal(adopted, retained is not null);

        if (adopted)
        {
            Assert.Same(header, retained);
            Assert.NotNull(retained!.FindProperty("HostCaption"));
            Assert.All(relationships, relationship => Assert.True(relationship.IsInModel));
            Assert.Null(retained.FindAnnotation(GraphAdjacencyDescriptor.AnnotationName));
        }
        else
        {
            Assert.Empty(remaining);
        }

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public void GetService_FixedInstanceStorage_UsesACheckedPrivateSlotWithoutInventingHostScopeColumns()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model =>
        {
            MappingDefinitions.ConfigureFixed(model);
            model.HasGraph<FixedGraph>(graph => graph.Adjacency(storage => storage.ToTables("FixedAdj")));
        });

        // Act
        var design = context.GetService<IDesignTimeModel>()
            .Model;

        var descriptor = GraphModelMapping.Get(design, typeof(FixedGraph));
        var tables = descriptor.Adjacency!
            .Tables
            .Select(table => design.FindEntityType(table.EntityName)!)
            .ToArray();

        // Assert
        Assert.All(
            tables,
            table =>
            {
                Assert.Equal(typeof(byte), table.FindProperty("ScopeSlot")!.ClrType);
                Assert.Contains(
                    table.GetCheckConstraints(),
                    check =>
                        check.Sql.Contains("ScopeSlot", StringComparison.Ordinal)
                        && check.Sql.Contains(" = 1", StringComparison.Ordinal));
            });

        Assert.Null(design.FindEntityType(typeof(FixedNode))!.FindProperty("ScopeSlot"));
        Assert.Equal(
            s_namesScopeSlot,
            tables
                .Single(table => table.GetTableName() == "FixedAdjScope")
                .FindPrimaryKey()!.Properties.Select(property => property.Name));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GetService_MultigraphOwnerUniqueness_UsesLogicalIdentityAndArcOrientationNotPairUniqueness(
        bool compact
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model =>
        {
            MappingDefinitions.ConfigureScim(model);
            model.HasGraph<ScimGraph>(graph => graph.Adjacency(storage =>
            {
                storage.ToTables("MultiAdj");

                if (compact)
                {
                    storage
                        .CompactNodeReferences()
                        .CompactOriginalReferences();
                }
            }));
        });

        // Act
        var design = context.GetService<IDesignTimeModel>()
            .Model;

        var descriptor = GraphModelMapping.Get(design, typeof(ScimGraph));
        var tables = descriptor.Adjacency!.Tables;
        var owner = design.FindEntityType(
            tables.Single(table =>
                    table.Role is GraphAdjacencyTableRole.MultiOwner)
                .EntityName)!;

        var arc = design.FindEntityType(
            tables.Single(table =>
                    table.Role is GraphAdjacencyTableRole.MultiArc)
                .EntityName)!;

        // Assert
        Assert.Equal(
            s_namesS0S1GenerationL0,
            owner.FindPrimaryKey()!.Properties.Select(property => property.Name));

        Assert.Equal(
            s_namesS0S1GenerationL0KindOrientation,
            arc.FindPrimaryKey()!.Properties.Select(property => property.Name));

        Assert.DoesNotContain(
            arc.GetKeys(),
            key => key.Properties.Any(property =>
                property.Name.StartsWith('F')));

        Assert.Contains(
            arc.GetForeignKeys(),
            key => key.PrincipalEntityType == owner
                && key.DeleteBehavior is DeleteBehavior.Cascade
                && key
                    .Properties
                    .Select(property => property.Name)
                    .SequenceEqual(s_namesS0S1GenerationL0Kind));

        Assert.DoesNotContain(tables, table => table.Role is GraphAdjacencyTableRole.SimpleArc);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GetService_NativeWitnesses_RetainCompleteScopeCanonicalIdAndPhysicalLocator(
        bool compact
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => GraphLiteralKeyComponentTests.Configure(
            model,
            adjacency: true,
            compactNodes: compact,
            compactOriginals: compact));

        // Act
        var design = context.GetService<IDesignTimeModel>()
            .Model;

        var descriptor = GraphModelMapping.Get(design, typeof(GraphLiteralKeyComponentTests.LiteralGraph));
        var adjacency = descriptor.Adjacency!;
        var arc = design.FindEntityType(
            adjacency.Tables.Single(table =>
                    table.Role is GraphAdjacencyTableRole.SimpleArc)
                .EntityName)!;

        var primary = arc.FindPrimaryKey()!
            .Properties
            .Select(property => property.Name)
            .ToArray();

        var checks = adjacency
            .Tables
            .SelectMany(table =>
                design.FindEntityType(table.EntityName)!.GetCheckConstraints())
            .Select(check => check.Sql)
            .ToArray();

        var originalForeignKeys = adjacency
            .Originals
            .Select(original => design
                .FindEntityType(original.WitnessTuple[0].EntityName)!
                .GetForeignKeys()
                .Single(key =>
                    key
                        .Properties
                        .Select(property => property.Name)
                        .SequenceEqual(original.WitnessTuple.Select(property => property.Name))
                    && key.PrincipalEntityType.GetTableName() == original.PrincipalTable.Name))
            .ToArray();

        // Assert
        Assert.Equal(
            compact
                ? s_namesS0S1GenerationKindFromNodeToNode
                : s_namesS0S1GenerationKindF0F1T0T1,
            primary);

        Assert.DoesNotContain("Source", primary);
        Assert.DoesNotContain("Orientation", primary);
        Assert.All(
            adjacency.Endpoints,
            endpoint =>
            {
                Assert.Equal(
                    s_namesTenantSourceIdStorageId,
                    endpoint.PrincipalTuple.Select(property => property.Name));

                Assert.All(endpoint.WitnessTuple, property => Assert.True(property.IsNullable));
                Assert.Equal(2, endpoint.CanonicalEqualityTuple.Count);
            });

        Assert.All(originalForeignKeys, key => Assert.Equal(DeleteBehavior.Cascade, key.DeleteBehavior));
        Assert.Contains(
            checks,
            sql => sql.Contains("IS NOT NULL", StringComparison.Ordinal)
                && sql.Contains("IS NULL", StringComparison.Ordinal)
                && sql.Contains(" = 0", StringComparison.Ordinal)
                && sql.Contains(" = 1", StringComparison.Ordinal));

        Assert.Contains(
            checks,
            sql => sql.Contains("ActiveProof", StringComparison.Ordinal)
                && !sql.Contains("TargetGeneration", StringComparison.Ordinal));

        Assert.Contains(
            checks,
            sql => sql.Contains("ActiveGeneration", StringComparison.Ordinal)
                && sql.Contains("TargetGeneration", StringComparison.Ordinal));

        Assert.All(
            arc
                .GetForeignKeys()
                .Where(key => key.PrincipalEntityType.GetTableName() == "LiteralAdjGeneration"),
            key => Assert.Equal(DeleteBehavior.Restrict, key.DeleteBehavior));

        Assert.DoesNotContain(
            design.FindEntityType(typeof(GraphLiteralKeyComponentTests.LiteralUser))!.GetProperties(),
            property => property.Name.Contains("Kind", StringComparison.Ordinal));

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public void GetService_GenerationAndActiveHeaderKeys_EnforceValidatedShapeWithoutInventingEpochOrMode()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model =>
        {
            MappingDefinitions.ConfigureBasic(model);
            model.HasGraph<BasicGraph>(graph => graph.Adjacency(storage => storage.ToTables("Fence")));
        });

        // Act
        var design = context.GetService<IDesignTimeModel>()
            .Model;

        var descriptor = GraphModelMapping.Get(design, typeof(BasicGraph));
        var adjacency = descriptor.Adjacency!;
        var header = design.FindEntityType(
            adjacency.Tables.Single(table =>
                    table.Role is GraphAdjacencyTableRole.Scope)
                .EntityName)!;

        var generation = design.FindEntityType(
            adjacency.Tables.Single(table =>
                    table.Role is GraphAdjacencyTableRole.Generation)
                .EntityName)!;

        var headerForeignKeys = header
            .GetForeignKeys()
            .ToArray();

        // Assert
        Assert.Equal(s_namesS0, header.FindPrimaryKey()!.Properties.Select(property => property.Name));
        Assert.Equal(
            s_namesS0Generation,
            generation.FindPrimaryKey()!.Properties.Select(property => property.Name));

        Assert.Contains(
            headerForeignKeys,
            key => key
                    .Properties
                    .Select(property => property.Name)
                    .SequenceEqual(s_namesS0ActiveGenerationActiveShapeActiveProof)
                && key
                    .PrincipalKey
                    .Properties
                    .Select(property => property.Name)
                    .SequenceEqual(s_namesS0GenerationShapeDigestCoverageValidated));

        Assert.Contains(
            headerForeignKeys,
            key => key
                .Properties
                .Select(property => property.Name)
                .SequenceEqual(s_namesS0TargetGenerationTargetShape));

        Assert.All(headerForeignKeys, key => Assert.Equal(DeleteBehavior.Restrict, key.DeleteBehavior));
        Assert.Equal(2, headerForeignKeys.Length);
        Assert.DoesNotContain(
            header.GetProperties(),
            property =>
                property.Name.StartsWith("Doka:Graph:", StringComparison.Ordinal));

        Assert.Equal("binary(32)", generation.FindProperty("ShapeDigest")!.GetColumnType());
        Assert.Equal("longblob", generation.FindProperty("ShapeDocument")!.GetColumnType());
        Assert.Null(header.FindProperty("StoreEpoch"));
        Assert.Null(header.FindProperty("TargetMode"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GetService_CompactOriginalWitnessUniqueness_PreservesNullableGroupsAndNonnullableReferenceKeys(
        bool compactNodes
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => GraphLiteralKeyComponentTests.Configure(
            model,
            adjacency: true,
            compactNodes: compactNodes,
            compactOriginals: true));

        // Act
        var design = context.GetService<IDesignTimeModel>()
            .Model;

        var adjacency = GraphModelMapping.Get(design, typeof(GraphLiteralKeyComponentTests.LiteralGraph))
            .Adjacency!;

        var map = design.FindEntityType(
            adjacency.Tables.Single(table =>
                    table.Role is GraphAdjacencyTableRole.CompactOriginal)
                .EntityName)!;

        var technical = new[] { "S0", "S1", "Generation", "Original" };

        // Assert
        // WHY: Validate each indexed original descriptor against its physical witness and identity columns.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var originalIndex = 0; originalIndex < adjacency.Originals.Count; originalIndex++)
        {
            var original = adjacency.Originals[originalIndex];

            var witness = original
                .WitnessTuple
                .Select(property => property.Name)
                .ToArray();

            var identity = s_namesS0S1GenerationSource
                .Concat(witness)
                .ToArray();

            Assert.All(witness, name => Assert.True(map.FindProperty(name)!.IsNullable));
            Assert.Contains(
                map.GetIndexes(),
                index => index.IsUnique
                    && index
                        .Properties
                        .Select(property => property.Name)
                        .SequenceEqual(identity));

            Assert.DoesNotContain(
                map.GetKeys(),
                key =>
                    key.Properties.Any(property => witness.Contains(property.Name)));
        }

        Assert.Contains(
            map.GetKeys(),
            key =>
                key
                    .Properties
                    .Select(property => property.Name)
                    .SequenceEqual(technical));

        Assert.All(technical, name => Assert.False(map.FindProperty(name)!.IsNullable));
        Assert.Contains(
            map.GetReferencingForeignKeys(),
            key =>
                key
                    .PrincipalKey
                    .Properties
                    .Select(property => property.Name)
                    .SequenceEqual(technical));

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }
}
