namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphRoleAcceptanceTests
{
    [Fact]
    public void Descriptor_ConfiguredComparerSnapshotNormalization_RunsOnceBeforeConstantManifestPublication()
    {
        // Arrange
        byte[] caller = [4, 5, 6];
        using var fixture = new OfflineModelFixture();
        var comparer = new ValueComparer<byte[]?>(
            (left, right) => left == null
                ? right == null
                : right != null && left[0] == right[0],
            value => value == null
                ? 0
                : value[0],
            value => NormalizingBinarySnapshotProbe.Snapshot(value));

        using var context = fixture.Create(model =>
        {
            MappingDefinitions.ConfigureBasic(model);
            var property = model
                .Entity<BasicEdge>()
                .Property(row => row.BinaryPayload)
                .HasColumnType("varbinary(128)")
                .HasMaxLength(128)
                .Metadata;

            property.SetValueComparer(comparer);
            model.HasGraph<BasicGraph>(graph => graph.Edges<BasicEdge>(edge => edge
                .HasData(
                    new GraphData<byte[]?>("normalized-constant"),
                    data => data
                        .SetConstant(row => row.BinaryPayload, caller))));
        });

        NormalizingBinarySnapshotProbe.Reset();

        // Act
        var descriptor = OfflineModelFixture.Descriptor<BasicGraph>(context);
        var role = OfflineModelFixture
            .Source<BasicEdge>(descriptor)
            .Roles
            .Single(value =>
                value is { Kind: GraphRoleKind.DataAssignment, Name: "normalized-constant" });

        caller[0] = 99;

        // Assert
        Assert.Equal(1, NormalizingBinarySnapshotProbe.Calls);
        Assert.Equal(new byte[] { 4 }, Assert.IsType<byte[]>(role.Constant!.Value));
        Assert.Contains(
            Convert.ToBase64String(new byte[] { 4 }),
            Assert.IsType<string>(context.Model.FindAnnotation("Doka:Graph:Manifest")!.Value),
            StringComparison.Ordinal);

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public void Descriptor_JoinBackedEndpoints_KeepPublicGuidIdentityAndAllThreeNativeTuples()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(MappingDefinitions.ConfigureJoinedEndpoints);
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        var scope = new ScopeKey(Guid.NewGuid(), Guid.NewGuid());
        var row = new JoinedEdge
        {
            TenantId = scope.TenantId,
            SourceId = scope.SourceId,
            FromStorageId = 10,
            ToStorageId = 20,
            Source = new JoinedNode
            {
                StorageId = 10,
                PublicId = first,
            },
            Target = new JoinedNode
            {
                StorageId = 20,
                PublicId = second,
            },
        };

        // Act
        var simple = OfflineModelFixture.Descriptor<JoinedSimpleGraph>(context);
        var multi = OfflineModelFixture.Descriptor<JoinedMultiGraph>(context);
        var simpleReference = context
            .Graph<JoinedSimpleGraph>()
            .InGraph(scope)
            .Reference;

        var multiReference = context
            .Graph<JoinedMultiGraph>()
            .InGraph(scope)
            .Reference;

        var observations = new[] { simple, multi }
            .Select(descriptor =>
            {
                var node = OfflineModelFixture.Source<JoinedNode>(descriptor);
                var edge = OfflineModelFixture.Source<JoinedEdge>(descriptor);
                var sourceRead = (Func<JoinedEdge, Guid>)edge.SourceKey!.Read!.Compile();
                var targetRead = (Func<JoinedEdge, Guid>)edge.TargetKey!.Read!.Compile();

                return (Node: node, Edge: edge, Source: sourceRead(row), Target: targetRead(row));
            })
            .ToArray();

        // Assert
        Assert.Equal(scope, simpleReference.Key);
        Assert.Equal(scope, multiReference.Key);
        Assert.Equal(typeof(SimpleEdgeKey<Guid>), simple.EdgeKeyType);
        Assert.Equal(typeof(Guid), multi.EdgeKeyType);
        Assert.All(
            observations,
            observation =>
            {
                var source = observation.Edge.SourceKey!;
                var target = observation.Edge.TargetKey!;
                Assert.Equal(typeof(Guid), source.CanonicalType);
                Assert.Equal(GraphEndpointBindingKind.PrincipalJoin, source.BindingKind);
                Assert.Equal(GraphEndpointBindingKind.PrincipalJoin, target.BindingKind);
                Assert.Equal(s_namesFromStorageId, source.DependentForeignKey.Select(property => property.Name));
                Assert.Equal(s_namesToStorageId, target.DependentForeignKey.Select(property => property.Name));
                Assert.Equal(s_namesStorageId, source.PrincipalKey.Select(property => property.Name));
                Assert.Equal(s_namesPublicId, source.CanonicalPrincipalKey.Select(property => property.Name));
                Assert.Equal(observation.Node.Path, source.PrincipalSourcePath);
                Assert.Equal(first, observation.Source);
                Assert.Equal(second, observation.Target);
            });

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Descriptor_ConditionalScimUserAndGroupProjections_PreserveExplicitOptionality(
        bool optional
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(
            optional
                ? MappingDefinitions.ConfigureOptionalScim
                : MappingDefinitions.ConfigureScim);

        // Act
        var descriptor = OfflineModelFixture.Descriptor<ScimGraph>(context);
        var node = OfflineModelFixture.Source<ResourceRow>(descriptor);
        var user = node.Roles.Single(role => role.Kind == GraphRoleKind.EntityProjection
            && role.ValueType == typeof(ScimUser));

        var group = node.Roles.Single(role => role.Kind == GraphRoleKind.EntityProjection
            && role.ValueType == typeof(ScimGroup));

        var predicates = node
            .Roles
            .Where(role => role.Kind == GraphRoleKind.EntityProjection
                && role.Flags.HasFlag(GraphRoleFlags.ConditionalProjection))
            .ToArray();

        var userPredicate = (Expression<Func<ResourceRow, bool>>)predicates.Single(role =>
                role.Name == typeof(ScimUser).FullName)
            .Expression!;

        var groupPredicate = (Expression<Func<ResourceRow, bool>>)predicates.Single(role =>
                role.Name == typeof(ScimGroup).FullName)
            .Expression!;

        // Assert
        Assert.Equal(optional, user.Flags.HasFlag(GraphRoleFlags.Optional));
        Assert.Equal(optional, group.Flags.HasFlag(GraphRoleFlags.Optional));
        Assert.Equal(2, predicates.Length);
        Assert.True(
            userPredicate
                .Compile()(new ResourceRow { Kind = 0 }));

        Assert.False(
            userPredicate
                .Compile()(new ResourceRow { Kind = 1 }));

        Assert.True(
            groupPredicate
                .Compile()(new ResourceRow { Kind = 1 }));

        Assert.False(
            groupPredicate
                .Compile()(new ResourceRow { Kind = 0 }));

        Assert.DoesNotContain(node.Roles, role => role.Kind == GraphRoleKind.SourceFilter);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("wrong")]
    public void Descriptor_HostDataProjection_DoesNotInheritTargetGraphScopeOrParticipationFilters(
        string variant
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => MappingDefinitions.ConfigureScopedProjection(model, variant));

        // Act
        var descriptor = OfflineModelFixture.Descriptor<ProjectionGraph>(context);
        var source = OfflineModelFixture.Source<ProjectionParticipation>(descriptor);
        var target = OfflineModelFixture.Source<ProjectionTarget>(descriptor);
        var navigation = source.Metadata.FindNavigation("Entity")!;

        // Assert
        Assert.Contains(
            source.Roles,
            role => role.Kind == GraphRoleKind.EntityProjection
                && role.ValueType == typeof(ProjectionTarget));

        Assert.DoesNotContain(source.Roles, role => role.Kind == GraphRoleKind.SourceFilter);
        Assert.Contains(target.Roles, role => role.Kind == GraphRoleKind.SourceFilter);
        Assert.Equal(
            variant == "missing"
                ? s_namesTargetId
                : s_namesOtherGraphIdTargetId,
            navigation.ForeignKey.Properties.Select(property => property.Name));

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public void Descriptor_ExplicitScopedProjection_UsesDeclaredScopePositionsAndCanReferenceHostStorageIdentity()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => MappingDefinitions.ConfigureScopedProjection(model, "matched"));

        // Act
        var descriptor = OfflineModelFixture.Descriptor<ProjectionGraph>(context);
        var source = OfflineModelFixture.Source<ProjectionParticipation>(descriptor);
        var target = OfflineModelFixture.Source<ProjectionTarget>(descriptor);
        var navigation = source.Metadata.FindNavigation("Entity")!;

        // Assert
        Assert.Contains(
            source.Roles,
            role => role.Kind == GraphRoleKind.EntityProjection
                && role.ValueType == typeof(ProjectionTarget));

        Assert.Equal(
            s_namesGraphIdTargetId,
            navigation.ForeignKey.Properties
                .Select(property => property.Name));

        Assert.Equal(
            s_namesPartitionIdStorageId,
            navigation.ForeignKey.PrincipalKey.Properties
                .Select(property => property.Name));

        Assert.Equal(
            "PartitionId",
            target.GraphKey!.Properties.Single()
                .Name);

        Assert.Equal(
            "Id",
            target.Key!.Properties.Single()
                .Name);

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public void Descriptor_CompositeShadowScopeIdentityEndpointsAndOwnerRoles_ReuseLateHostProperties()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => MappingDefinitions.ConfigureShadowComponents(model));

        // Act
        var descriptor = OfflineModelFixture.Descriptor<ShadowComponentGraph>(context);
        var node = OfflineModelFixture.Source<ResourceRow>(descriptor);
        var edge = OfflineModelFixture.Source<MembershipRow>(descriptor);
        var window = OfflineModelFixture.Source<ShadowComponentWindow>(descriptor);

        // Assert
        Assert.Equal(
            s_namesShadowTenantShadowSource,
            node.GraphKey!.Properties
                .Select(property => property.Name));

        Assert.Equal(s_namesShadowKindShadowLocalId, node.Key!.Properties.Select(property => property.Name));
        Assert.Equal(
            s_namesShadowFromKindShadowFromLocalId,
            edge.SourceKey!.Properties
                .Select(property => property.Name));

        Assert.Equal(
            s_namesShadowToKindShadowToLocalId,
            edge.TargetKey!.Properties
                .Select(property => property.Name));

        Assert.All(node.GraphKey.Properties.Concat(node.Key.Properties), property => Assert.True(property.IsShadow));
        Assert.Equal(
            s_namesShadowKindShadowLocalId,
            window
                .Roles
                .Single(role =>
                    role.Kind == GraphRoleKind.WindowNodeOwner)
                .Properties
                .Select(property => property.Name));

        Assert.Contains(
            window.Metadata.GetForeignKeys(),
            key => key.PrincipalEntityType == node.Metadata
                && key
                    .Properties
                    .Select(property => property.Name)
                    .SequenceEqual(s_namesShadowTenantShadowSourceShadowKindShadowLocalId));

        Assert.Null(node.Metadata.FindProperty("ShadowKnd"));
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }
}
