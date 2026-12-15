namespace Doka.EntityFrameworkCore.Graph.Tests;

/// <summary>Checks real owner paths without inventing graph coordinates or global owner uniqueness.</summary>
public sealed class GraphFeatureOwnerIndexTests
{
    // WHY: These finite name/key inputs are only read or copied; reuse their arrays across cases.
    private static readonly string[] s_namesFromStorageIdToStorageIdTenantIdSourceIdStorageId =
    [
        "FromStorageId", "ToStorageId", "TenantId", "SourceId", "StorageId",
    ];

    private static readonly string[] s_namesId = ["Id"];
    private static readonly string[] s_namesTenantGraphId = ["Tenant", "Graph", "Id"];
    private static readonly string[] s_namesTenantGraphOwner = ["Tenant", "Graph", "Owner"];

    /// <summary>Checks every auxiliary owner level with and without directly mapped graph coordinates.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Descriptor_AuxiliaryOwnerPaths_PreserveActualColumnsAndCompleteDomainDiscovery(
        bool scoped
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => GraphFeatureOwnerIndexModel.Configure(model, scoped));

        // Act
        var descriptor = OfflineModelFixture.Descriptor<FeatureGraph>(context);
        var model = context.GetService<IDesignTimeModel>()
            .Model;

        var node = model.FindEntityType(typeof(FeatureNode))!;
        var edge = model.FindEntityType(typeof(FeatureEdge))!;
        var rule = model.FindEntityType(typeof(FeatureRule))!;
        var window = model.FindEntityType(typeof(FeatureWindow))!;
        var exception = model.FindEntityType(typeof(FeatureExclusion))!;
        var duration = model.FindEntityType(typeof(FeatureDuration))!;

        // Assert
        AssertPath(node, "Id", "Tenant", "Graph", "StorageId");
        AssertPath(edge, "Id", "Tenant", "Graph", "StorageId");
        AssertPath(
            rule,
            scoped
                ? ["Id", "Tenant", "Graph", "Owner", "StorageId"]
                : ["Id", "Owner", "StorageId"]);

        AssertPath(
            window,
            scoped
                ? ["Tenant", "Graph", "Owner"]
                : ["Owner"]);

        AssertPath(
            rule,
            scoped
                ? ["Tenant", "Graph", "Owner"]
                : ["Owner"]);

        AssertPath(
            exception,
            scoped
                ? ["Tenant", "Graph", "Rule"]
                : ["Rule"]);

        AssertPath(
            duration,
            scoped
                ? ["Tenant", "Graph", "Owner"]
                : ["Owner"]);

        Assert.All(
            new[]
            {
                node,
                edge,
                rule,
                window,
                exception,
                duration,
            },
            entity => Assert.DoesNotContain(entity.GetProperties(), property => property.IsShadowProperty()));

        if (scoped)
        {
            Assert.Contains(
                window.GetForeignKeys(),
                key => key.PrincipalEntityType == node
                    && Names(key.Properties)
                        .SequenceEqual(s_namesTenantGraphOwner)
                    && Names(key.PrincipalKey.Properties)
                        .SequenceEqual(s_namesTenantGraphId));
        }
        else
        {
            AssertUnscopedOwners(descriptor, rule, window, exception, duration);
        }

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    private static void AssertUnscopedOwners(
        GraphModelDescriptor descriptor,
        IEntityType rule,
        IEntityType window,
        IEntityType exception,
        IEntityType duration
    )
    {
        Assert.Contains(GraphSchemaIntegrityObligation.NativeRelationshipIntegrity, descriptor.IntegrityObligations);

        Assert.All(
            new[] { rule, window, exception, duration },
            entity =>
            {
                Assert.Null(entity.FindProperty("Graph"));
                Assert.Null(entity.FindProperty("Tenant"));
                Assert.Empty(entity.GetForeignKeys());
            });

        Assert.DoesNotContain(
            rule.GetKeys(),
            key => Names(key.Properties)
                .SequenceEqual(s_namesId));

        Assert.DoesNotContain(
            rule.GetIndexes(),
            index => index.IsUnique
                && Names(index.Properties)
                    .SequenceEqual(s_namesId));
    }

    /// <summary>Uses actual principal and storage endpoint paths for a joined simple owner.</summary>
    [Fact]
    public void Descriptor_JoinedSimpleOwnerDiscovery_IndexesActualPrincipalsAndNativeEdgeColumns()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(MappingDefinitions.ConfigureJoinedEndpoints);

        // Act
        _ = OfflineModelFixture.Descriptor<JoinedSimpleGraph>(context);
        var model = context.GetService<IDesignTimeModel>()
            .Model;

        var node = model.FindEntityType(typeof(JoinedNode))!;
        var edge = model.FindEntityType(typeof(JoinedEdge))!;

        // Assert
        AssertPath(node, "PublicId", "TenantId", "SourceId", "StorageId");
        AssertPath(edge, "FromStorageId", "ToStorageId", "TenantId", "SourceId", "StorageId");
        var nativeOwnerPath = Assert.Single(
            edge.GetIndexes(),
            index => Names(index.Properties)
                .Take(5)
                .SequenceEqual(s_namesFromStorageIdToStorageIdTenantIdSourceIdStorageId));

        Assert.DoesNotContain(nativeOwnerPath.Properties, property => property.Name is "PublicId");

        // WHY: The shared Host edge already owns PublicId for JoinedMultiGraph. Only the
        // simple endpoint lookup must use real storage FKs instead of that unrelated property.
        Assert.False(edge.FindProperty("PublicId")!.IsShadowProperty());
        Assert.DoesNotContain(
            edge.GetProperties(),
            property => property.Name is "GraphId" || property.IsShadowProperty());

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>Preserves root kind and component order for native simple edge owner discovery.</summary>
    [Theory]
    [InlineData(GraphKind.Directed)]
    [InlineData(GraphKind.Undirected)]
    [InlineData(GraphKind.Mixed)]
    public void Get_ComponentSimpleOwnerDiscovery_PreservesActualIdentityAndGraphSuffix(
        GraphKind kind
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => MappingDefinitions.ConfigureSimpleOwners(model, kind));

        // Act
        var descriptor = GraphModelMapping.Get(
            context.Model,
            kind switch
            {
                GraphKind.Directed => typeof(OwnerDirectedGraph),
                GraphKind.Undirected => typeof(OwnerUndirectedGraph),
                _ => typeof(OwnerMixedGraph),
            });

        var model = context.GetService<IDesignTimeModel>()
            .Model;

        var edge = model.FindEntityType(
            descriptor.Sources.Single(source => source.Kind == GraphSourceKind.Edge)
                .Metadata.Name)!;

        // Assert
        AssertPath(
            edge,
            kind is GraphKind.Mixed
                ?
                [
                    "FromKind", "FromLocalId", "TargetKind", "ToLocalId", "Direction", "TenantId", "SourceId",
                    "StorageId",
                ]
                : ["FromKind", "FromLocalId", "TargetKind", "ToLocalId", "TenantId", "SourceId", "StorageId"]);

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    private static void AssertPath(
        IReadOnlyEntityType entity,
        params string[] prefix
    ) => Assert.Contains(
        entity.GetIndexes(),
        index => Names(index.Properties)
                .Take(prefix.Length)
                .SequenceEqual(prefix)
            && !index.IsUnique);

    private static IEnumerable<string> Names(
        IEnumerable<IReadOnlyProperty> properties
    ) => properties.Select(property => property.Name);
}
