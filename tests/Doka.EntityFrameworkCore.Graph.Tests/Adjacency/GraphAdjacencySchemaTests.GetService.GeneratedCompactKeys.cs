namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphAdjacencySchemaTests
{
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
}
