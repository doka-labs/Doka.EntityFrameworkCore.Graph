namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphAdjacencyModelTests
{
    [Theory]
    [InlineData("index")]
    [InlineData("column")]
    [InlineData("check")]
    [InlineData("relationship")]
    public void Descriptor_UnconsumedHostPayload_ChangesPreserveTheCompleteStorageDocument(
        string variant
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var baseline = fixture.Create(model =>
        {
            MappingDefinitions.ConfigureBasic(model);
            model.HasGraph<BasicGraph>(graph => graph.Adjacency(storage => storage.ToTables("StableAdj")));
        });

        using var changed = fixture.Create(model =>
        {
            MappingDefinitions.ConfigureBasic(model);
            model.HasGraph<BasicGraph>(graph => graph.Adjacency(storage => storage.ToTables("StableAdj")));

            if (variant == "index")
            {
                model
                    .Entity<BasicEdge>()
                    .HasIndex(row => row.Note, "HostPayload");
            }
            else if (variant == "column")
            {
                model
                    .Entity<BasicEdge>()
                    .Property(row => row.Note)
                    .HasColumnName("HostCaption");
            }
            else if (variant == "check")
            {
                model
                    .Entity<BasicEdge>()
                    .ToTable(
                        "BasicEdges",
                        table =>
                            table.HasCheckConstraint("HostPayloadOnly", "Note IS NULL OR CHAR_LENGTH(Note) <= 200"));
            }
            else
            {
                model
                    .Entity<PayloadOwner>()
                    .ToTable("HostPayloadOwners")
                    .UseStorageEngine("InnoDB")
                    .HasKey(row => row.Id);

                model
                    .Entity<BasicEdge>()
                    .Property<long?>("HostPayloadOwnerId");

                model
                    .Entity<BasicEdge>()
                    .HasOne<PayloadOwner>()
                    .WithMany()
                    .HasForeignKey("HostPayloadOwnerId")
                    .OnDelete(DeleteBehavior.Restrict);
            }
        });

        // Act
        var first = OfflineModelFixture.Descriptor<BasicGraph>(baseline)
            .StorageShape!;

        var second = OfflineModelFixture.Descriptor<BasicGraph>(changed)
            .StorageShape!;

        var host = changed
            .GetService<IDesignTimeModel>()
            .Model
            .FindEntityType(typeof(BasicEdge))!;

        // Assert
        Assert.Equal(first, second);
        Assert.Equal(
            variant == "index",
            host
                .GetIndexes()
                .Any(index => index.Name == "HostPayload"));

        Assert.Equal(
            variant == "column"
                ? "HostCaption"
                : "Note",
            host.FindProperty("Note")!.GetColumnName());

        Assert.Equal(
            variant == "check",
            host
                .GetCheckConstraints()
                .Any(check => check.ModelName == "HostPayloadOnly"));

        Assert.Equal(
            variant == "relationship",
            host
                .GetForeignKeys()
                .Any(key =>
                    key.PrincipalEntityType.ClrType == typeof(PayloadOwner)));

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public void Descriptor_OrdinaryOpaqueTimeConversion_HasSymbolicShape()
    {
        // Arrange
        var offset = TimeSpan.FromHours(3);
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model =>
        {
            MappingDefinitions.ConfigureBasic(model);
            model.HasGraph<BasicGraph>(graph => graph
                .Adjacency(storage => storage.ToTables("Opaque"))
                .Time(time => time.UseInputConverter(value => DateTime.SpecifyKind(value - offset, DateTimeKind.Utc))));
        });

        // Act
        var descriptor = OfflineModelFixture.Descriptor<BasicGraph>(context);
        var actual = descriptor.TimePolicy!.ToUtc(new DateTime(2026, 1, 1, 12, 0, 0));
        var document = descriptor.StorageShape!.Document;

        // Assert
        Assert.Equal(
            new DateTime(
                2026,
                1,
                1,
                9,
                0,
                0,
                DateTimeKind.Utc),
            actual);

        Assert.Contains("opaque-delegate", document, StringComparison.Ordinal);
        Assert.DoesNotContain("RuntimeHelpers", document, StringComparison.Ordinal);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public void Descriptor_Host_FilterShapePreservesExpressionStructureWithoutCurrentContextOrTenantValues()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var first = TenantContext(fixture, 123456789);
        using var second = TenantContext(fixture, 987654321);

        // Act
        var left = OfflineModelFixture.Descriptor<BasicGraph>(first)
            .StorageShape!;

        var right = OfflineModelFixture.Descriptor<BasicGraph>(second)
            .StorageShape!;

        // Assert
        Assert.Equal(left, right);
        Assert.Contains("TenantId", left.Document, StringComparison.Ordinal);
        Assert.Contains("opaque-value", left.Document, StringComparison.Ordinal);
        Assert.DoesNotContain("123456789", left.Document, StringComparison.Ordinal);
        Assert.DoesNotContain("987654321", left.Document, StringComparison.Ordinal);
    }

    [Fact]
    public void Descriptor_HostPayloadProjection_NeverCreatesAnAdditionalEndpointParticipationPrincipal()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model =>
        {
            MappingDefinitions.ConfigureScim(model);
            model.HasGraph<ScimGraph>(graph => graph.Adjacency(storage => storage.ToTables("PayloadAdj")));
        });

        // Act
        var descriptor = OfflineModelFixture.Descriptor<ScimGraph>(context);
        var endpoints = descriptor.Adjacency!.Endpoints;

        // Assert
        Assert.All(endpoints, endpoint => Assert.Equal(typeof(ResourceRow).FullName, endpoint.PrincipalEntityName));
        Assert.DoesNotContain(
            endpoints,
            endpoint => endpoint.PrincipalEntityName == typeof(ScimUser).FullName
                || endpoint.PrincipalEntityName == typeof(ScimGroup).FullName);

        Assert.Equal(
            2,
            descriptor
                .Sources
                .Single(source => source.Metadata.ClrType == typeof(ResourceRow))
                .Roles
                .Count(role => role.Kind is GraphRoleKind.EntityProjection && role.NavigationName is not null));
    }

    [Theory]
    [InlineData("same", true)]
    [InlineData("column", false)]
    [InlineData("converter", false)]
    [InlineData("collation", false)]
    public void Descriptor_StorageDocument_IsDeterministicAndChangesWithConsumedNativeRepresentation(
        string variant,
        bool equal
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var baseline = fixture.Create(model => GraphLiteralKeyComponentTests.Configure(model, adjacency: true));
        using var changed = fixture.Create(model =>
        {
            GraphLiteralKeyComponentTests.Configure(model, adjacency: true);

            if (variant == "column")
            {
                model
                    .Entity<GraphLiteralKeyComponentTests.LiteralUser>()
                    .Property(row => row.Id)
                    .HasColumnName("NativeUserIdentifier");
            }

            if (variant is "converter" or "collation")
            {
                model
                    .Entity<GraphLiteralKeyComponentTests.LiteralUser>()
                    .Property(row => row.Id)
                    .HasConversion<string>()
                    .HasMaxLength(36);

                model
                    .Entity<GraphLiteralKeyComponentTests.LiteralGroup>()
                    .Property(row => row.Id)
                    .HasConversion<string>()
                    .HasMaxLength(36);
            }

            if (variant == "collation")
            {
                model
                    .Entity<GraphLiteralKeyComponentTests.LiteralUser>()
                    .Property(row => row.Id)
                    .UseCollation("ascii_bin");

                model
                    .Entity<GraphLiteralKeyComponentTests.LiteralGroup>()
                    .Property(row => row.Id)
                    .UseCollation("ascii_bin");
            }
        });

        // Act
        var first = OfflineModelFixture.Descriptor<GraphLiteralKeyComponentTests.LiteralGraph>(baseline)
            .StorageShape!;

        var second = OfflineModelFixture.Descriptor<GraphLiteralKeyComponentTests.LiteralGraph>(changed)
            .StorageShape!;

        // Assert
        Assert.Equal(equal, first.Document == second.Document);
        Assert.Equal(equal, first.DigestHex == second.DigestHex);
        Assert.DoesNotContain("RuntimeHelpers", first.Document, StringComparison.Ordinal);
        Assert.DoesNotContain("TargetMode", first.Document, StringComparison.Ordinal);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public void Descriptor_ExistingNarrowNodeAndOriginalPrincipals_AreReusedWithoutMappingTables()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model =>
        {
            MappingDefinitions.ConfigureBasic(model);
            model.HasGraph<BasicGraph>(graph => graph.Adjacency(storage => storage
                .ToTables("Narrow")
                .CompactNodeReferences()
                .CompactOriginalReferences()));
        });

        // Act
        var adjacency = OfflineModelFixture.Descriptor<BasicGraph>(context)
            .Adjacency!;

        // Assert
        Assert.Equal(3, adjacency.Tables.Count);
        Assert.DoesNotContain(
            adjacency.Tables,
            table => table.Role is GraphAdjacencyTableRole.CompactNode
                or GraphAdjacencyTableRole.CompactOriginal);

        Assert.All(
            adjacency.Endpoints,
            endpoint => Assert.Equal(
                s_namesGraphIdStorageId,
                endpoint.PrincipalTuple.Select(property => property.Name)));
    }

    [Theory]
    [InlineData(false, false, 3)]
    [InlineData(false, true, 4)]
    [InlineData(true, false, 4)]
    [InlineData(true, true, 5)]
    public void Descriptor_ExplicitLayouts_PublishOnlySelectedTablesAndFullNativeDecoder(
        bool compactNodes,
        bool compactOriginals,
        int tableCount
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => GraphLiteralKeyComponentTests.Configure(
            model,
            adjacency: true,
            compactNodes: compactNodes,
            compactOriginals: compactOriginals));

        // Act
        var descriptor = OfflineModelFixture.Descriptor<GraphLiteralKeyComponentTests.LiteralGraph>(context);
        var adjacency = descriptor.Adjacency;
        var shape = descriptor.StorageShape;
        var native = descriptor.NativeFacts!;

        // Assert
        Assert.NotNull(adjacency);
        Assert.Equal(tableCount, adjacency.Tables.Count);
        Assert.Equal(compactNodes, adjacency.Tables.Any(table => table.Role is GraphAdjacencyTableRole.CompactNode));
        Assert.Equal(
            compactOriginals,
            adjacency.Tables.Any(table =>
                table.Role is GraphAdjacencyTableRole.CompactOriginal));

        Assert.Equal(s_indices1And2, adjacency.Originals.Select(original => original.Slot));
        Assert.Equal(
            2,
            adjacency
                .Endpoints
                .Select(endpoint => endpoint.Slot)
                .Distinct()
                .Count());

        Assert.All(
            adjacency.Endpoints,
            endpoint =>
            {
                Assert.Equal(2, endpoint.CanonicalKey.Components.Count);
                Assert.Equal(4, endpoint.PrincipalTuple.Count);
                Assert.Equal(endpoint.PrincipalTuple.Count, endpoint.WitnessTuple.Count);
                Assert.Equal(typeof(byte), endpoint.CanonicalKey.Components[0].ClrType);
                Assert.Null(endpoint.CanonicalKey.Components[0].Property);
            });

        Assert.NotNull(shape);
        Assert.Equal(GraphManifest.StorageFormat, shape.Format);
        Assert.Equal(
            adjacency.Checks.Select(check => check.EntityName),
            descriptor.StorageChecks.Select(check => check.EntityName));

        Assert.All(
            adjacency.Checks,
            check => Assert.Equal(
                check.Sql,
                descriptor.StorageChecks.Single(captured => captured.EntityName == check.EntityName)
                    .Sql));

        Assert.Equal(64, shape.DigestHex.Length);
        Assert.Equal(
            Convert.ToHexString(
                SHA256.HashData(
                    Encoding.UTF8.GetBytes(shape.Document))),
            shape.DigestHex);

        Assert.All(
            adjacency.Tables,
            table => Assert.Contains(
                native.Properties,
                property => property.EntityName == table.EntityName));

        Assert.DoesNotContain(
            context
                .Model
                .GetEntityTypes()
                .SelectMany(entity => entity.GetProperties()),
            property => property.Name is "StoreEpoch" or "TargetMode");

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }
}
