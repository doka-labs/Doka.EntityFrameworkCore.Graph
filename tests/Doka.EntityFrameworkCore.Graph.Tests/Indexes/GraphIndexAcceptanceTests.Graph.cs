namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphIndexAcceptanceTests
{
    [Theory]
    [InlineData(GraphKind.Directed, EdgeKind.Directed)]
    [InlineData(GraphKind.Undirected, EdgeKind.Undirected)]
    public void Graph_ExclusiveFixedSimpleOwnerKind_IsConstrainedOnTheRootDirectionColumn(
        GraphKind kind,
        EdgeKind expected
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => MappingDefinitions.ConfigureSimpleOwners(model, kind));

        // Act
        _ = kind == GraphKind.Directed
            ? (object)context.Graph<OwnerDirectedGraph>()
            : context.Graph<OwnerUndirectedGraph>();

        var design = context.GetService<IDesignTimeModel>()
            .Model;

        var window = design.FindEntityType(typeof(OwnerWindow))!;
        var parent = design.FindEntityType(typeof(OwnerFixedEdge))!;
        var constraints = window
            .GetCheckConstraints()
            .Where(constraint =>
                constraint.Name is { } name && name.StartsWith("DGCK_", StringComparison.Ordinal))
            .ToArray();

        // Assert
        var singleConstraint = Assert.Single(constraints);
        Assert.Contains("edge_direction", singleConstraint.Sql, StringComparison.Ordinal);
        Assert.Matches(
            @"edge_direction`?\s*=\s*" + ((int)expected).ToString(CultureInfo.InvariantCulture),
            singleConstraint.Sql);

        Assert.DoesNotContain("`Kind`", singleConstraint.Sql, StringComparison.Ordinal);
        Assert.Null(parent.FindProperty("Direction"));
        if (kind == GraphKind.Directed)
        {
            Assert.Contains(
                window.GetForeignKeys(),
                key => key.PrincipalEntityType == parent
                    && key
                        .Properties
                        .Select(property => property.Name)
                        .SequenceEqual(s_namesTenantIdSourceIdKindFromLocalIdTargetKindToLocalId));
        }
        else
        {
            Assert.DoesNotContain(window.GetForeignKeys(), key => key.PrincipalEntityType == parent);
            Assert.Contains(
                GraphSchemaIntegrityObligation.JoinBackedOwnerIntegrity,
                GraphModelMapping.Get(context.Model, typeof(OwnerUndirectedGraph))
                    .IntegrityObligations);
        }

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public void Graph_MixedOwner_KeepsMappedDirectionAndRequiresOrientationQualification()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => MappingDefinitions.ConfigureSimpleOwners(model, GraphKind.Mixed));

        // Act
        _ = context.Graph<OwnerMixedGraph>();
        var design = context.GetService<IDesignTimeModel>()
            .Model;

        var window = design.FindEntityType(typeof(OwnerWindow))!;
        var parent = design.FindEntityType(typeof(OwnerMixedEdge))!;
        var descriptor = GraphModelMapping.Get(context.Model, typeof(OwnerMixedGraph));
        var constraint = window
            .GetCheckConstraints()
            .Single(check =>
                check.Name is { } name && name.StartsWith("DGCK_", StringComparison.Ordinal));

        // Assert
        Assert.DoesNotContain(window.GetForeignKeys(), key => key.PrincipalEntityType == parent);
        Assert.Equal(
            "Direction",
            OfflineModelFixture.Source<OwnerMixedEdge>(descriptor)
                .EdgeKind!.Name);

        Assert.Contains(GraphSchemaIntegrityObligation.JoinBackedOwnerIntegrity, descriptor.IntegrityObligations);
        Assert.Contains("edge_direction", constraint.Sql, StringComparison.Ordinal);
        Assert.Contains("IN", constraint.Sql, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("`Kind`", constraint.Sql, StringComparison.Ordinal);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public void Graph_JoinedPublicGuidEndpoints_UseScopedLongStorageFKsAndSeparateCanonicalUniqueness()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(MappingDefinitions.ConfigureJoinedEndpoints);

        // Act
        _ = context.Graph<JoinedSimpleGraph>();
        _ = context.Graph<JoinedMultiGraph>();
        var node = context.Model.FindEntityType(typeof(JoinedNode))!;
        var edge = context.Model.FindEntityType(typeof(JoinedEdge))!;
        var relationships = edge
            .GetForeignKeys()
            .Where(key => key.PrincipalEntityType == node)
            .ToArray();

        var ddl = context.Database.GenerateCreateScript();
        _output.WriteLine(ddl);

        // Assert
        Assert.Equal(4, relationships.Length);
        Assert.Contains(
            relationships,
            key => Names(key.Properties)
                    .SequenceEqual(s_namesTenantIdSourceIdFromStorageId)
                && Names(key.PrincipalKey.Properties)
                    .SequenceEqual(s_namesTenantIdSourceIdStorageId));

        Assert.Contains(
            relationships,
            key => Names(key.Properties)
                    .SequenceEqual(s_namesTenantIdSourceIdToStorageId)
                && Names(key.PrincipalKey.Properties)
                    .SequenceEqual(s_namesTenantIdSourceIdStorageId));

        Assert.Contains(
            relationships,
            key => Names(key.Properties)
                .SequenceEqual(s_namesFromStorageId));

        Assert.Contains(
            relationships,
            key => Names(key.Properties)
                .SequenceEqual(s_namesToStorageId));

        Assert.All(
            relationships,
            key => Assert.All(
                key.Properties.Zip(key.PrincipalKey.Properties),
                pair =>
                    Assert.Equal(pair.First.ClrType, pair.Second.ClrType)));

        Assert.DoesNotContain(relationships, key => key.Properties.Any(property => property.Name == "PublicId"));
        Assert.True(
            node
                .GetIndexes()
                .Any(index => index.IsUnique
                    && Names(index.Properties)
                        .SequenceEqual(s_namesTenantIdSourceIdPublicId))
            || node
                .GetKeys()
                .Any(key => Names(key.Properties)
                    .SequenceEqual(s_namesTenantIdSourceIdPublicId)));

        Assert.Contains(
            edge.GetIndexes(),
            index => Names(index.Properties)
                .Take(3)
                .SequenceEqual(s_namesTenantIdSourceIdFromStorageId));

        Assert.Contains(
            edge.GetIndexes(),
            index => Names(index.Properties)
                .Take(3)
                .SequenceEqual(s_namesTenantIdSourceIdToStorageId));

        Assert.Contains("FOREIGN KEY (`TenantId`, `SourceId`, `FromStorageId`)", ddl, StringComparison.Ordinal);
        Assert.Contains(
            "REFERENCES `JoinedNodes` (`TenantId`, `SourceId`, `StorageId`)",
            ddl,
            StringComparison.Ordinal);

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public void Graph_UniqueSupersetAlone_DoesNotProveNodeIdentityEvenWithoutEndpointRelationships()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model =>
        {
            MappingDefinitions.ConfigureBasicHost(model);
            model
                .Entity<BasicNode>()
                .HasIndex(
                    row => new
                    {
                        row.GraphId,
                        row.Id,
                        row.Rank,
                    },
                    "OnlyHostSuperset")
                .IsUnique()
                .HasDatabaseName("OnlyHostSuperset");

            model.HasGraph<BasicGraph>(graph =>
            {
                graph.IsDirected();
                graph.Instances<BasicScope>(instance => instance.HasGraphKey(row => row.Id));
                graph.Nodes<BasicNode>(node => node
                    .HasGraphKey(row => row.GraphId)
                    .HasNodeKey(row => row.Id));
            });
        });

        // Act
        _ = context.Graph<BasicGraph>();
        var node = context.Model.FindEntityType(typeof(BasicNode))!;

        // Assert
        Assert.DoesNotContain(
            node.GetKeys(),
            key =>
                Names(key.Properties)
                    .SequenceEqual(s_namesGraphIdId));

        Assert.Contains(
            node.GetIndexes(),
            index => index.IsUnique
                && Names(index.Properties)
                    .SequenceEqual(s_namesGraphIdId));

        Assert.Contains(node.GetIndexes(), index => index.GetDatabaseName() == "OnlyHostSuperset" && index.IsUnique);
    }

    [Fact]
    public void Graph_UniqueSuperset_DoesNotReplaceScopedIdentityOrAnActualPrincipalKey()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model =>
        {
            MappingDefinitions.ConfigureBasicHost(model);
            model
                .Entity<BasicNode>()
                .HasIndex(
                    row => new
                    {
                        row.GraphId,
                        row.Id,
                        row.Rank,
                    },
                    "HostSuperset")
                .IsUnique()
                .HasDatabaseName("HostSuperset");

            model
                .Entity<BasicNode>()
                .HasIndex(
                    row => new
                    {
                        row.GraphId,
                        row.Id,
                    },
                    "HostUniqueIndex")
                .IsUnique()
                .HasDatabaseName("HostUniqueIndex");

            MappingDefinitions.DeclareBasic(model);
        });

        // Act
        _ = context.Graph<BasicGraph>();
        var node = context.Model.FindEntityType(typeof(BasicNode))!;
        var edge = context.Model.FindEntityType(typeof(BasicEdge))!;
        var endpoints = edge
            .GetForeignKeys()
            .Where(key => key.PrincipalEntityType == node)
            .ToArray();

        // Assert
        Assert.Contains(node.GetIndexes(), index => index.GetDatabaseName() == "HostSuperset" && index.IsUnique);
        Assert.Contains(node.GetIndexes(), index => index.GetDatabaseName() == "HostUniqueIndex" && index.IsUnique);
        Assert.Contains(
            node.GetKeys(),
            key => Names(key.Properties)
                .SequenceEqual(s_namesGraphIdId));

        Assert.Equal(2, endpoints.Length);
        Assert.All(endpoints, key => Assert.Equal(s_namesGraphIdId, Names(key.PrincipalKey.Properties)));
        Assert.Contains(
            endpoints,
            key => Names(key.Properties)
                .SequenceEqual(s_namesGraphIdFromId));

        Assert.Contains(
            endpoints,
            key => Names(key.Properties)
                .SequenceEqual(s_namesGraphIdToId));
    }

    [Fact]
    public void Graph_GloballyUniqueNodePrimaryKey_StillRequiresScopedEndpointForeignKeys()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model =>
        {
            MappingDefinitions.ConfigureBasicHost(model);
            model
                .Entity<BasicNode>()
                .HasKey(row => row.Id);

            MappingDefinitions.DeclareBasic(model);
        });

        // Act
        _ = context.Graph<BasicGraph>();
        var edge = context.Model.FindEntityType(typeof(BasicEdge))!;
        var endpoints = edge
            .GetForeignKeys()
            .Where(key => key.PrincipalEntityType.ClrType == typeof(BasicNode))
            .ToArray();

        // Assert
        Assert.Equal(2, endpoints.Length);
        Assert.All(
            endpoints,
            key =>
            {
                Assert.Equal("GraphId", key.Properties[0].Name);
                Assert.Equal(s_namesGraphIdId, Names(key.PrincipalKey.Properties));
                Assert.False(key.PrincipalKey.IsPrimaryKey());
                Assert.Equal(DeleteBehavior.Restrict, key.DeleteBehavior);
            });
    }
}
