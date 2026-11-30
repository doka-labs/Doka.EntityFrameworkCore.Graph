namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed class GraphRoleAcceptanceTests
{
    // WHY: These finite name/key inputs are only read or copied; reuse their arrays across cases.
    private static readonly bool[] s_booleanCasesTrueFalse = [true, false];
    private static readonly string[] s_namesEdgeId = ["EdgeId"];

    private static readonly string[] s_namesFirstKindSecondLocalIdKindFirstLocalIdSecondKind =
    [
        "First.Kind", "Second.LocalId", "Kind", "First.LocalId", "Second.Kind",
    ];

    private static readonly string[] s_namesFromStorageId = ["FromStorageId"];
    private static readonly string[] s_namesGraphAddress0 = ["GraphAddress0"];
    private static readonly string[] s_namesGraphAddress0OwnerAddress0 = ["GraphAddress0", "OwnerAddress0"];
    private static readonly string[] s_namesGraphIdFromIdToId = ["GraphId", "FromId", "ToId"];
    private static readonly string[] s_namesGraphIdTargetId = ["GraphId", "TargetId"];
    private static readonly string[] s_namesGroupKindGroupLocalId = ["GroupKind", "GroupLocalId"];
    private static readonly string[] s_namesId = ["Id"];
    private static readonly string[] s_namesKindLocalId = ["Kind", "LocalId"];

    private static readonly string[] s_namesKindToLocalIdDirectionFromLocalIdTargetKind =
    [
        "Kind", "ToLocalId", "Direction", "FromLocalId", "TargetKind",
    ];

    private static readonly string[] s_namesMemberKindMemberLocalId = ["MemberKind", "MemberLocalId"];
    private static readonly string[] s_namesOtherGraphIdTargetId = ["OtherGraphId", "TargetId"];
    private static readonly string[] s_namesPartitionIdStorageId = ["PartitionId", "StorageId"];
    private static readonly string[] s_namesPublicId = ["PublicId"];
    private static readonly string[] s_namesRuleId = ["RuleId"];
    private static readonly string[] s_namesRuleKindRuleLocalId = ["RuleKind", "RuleLocalId"];
    private static readonly string[] s_namesShadowFromKindShadowFromLocalId = ["ShadowFromKind", "ShadowFromLocalId"];
    private static readonly string[] s_namesShadowKindShadowLocalId = ["ShadowKind", "ShadowLocalId"];
    private static readonly string[] s_namesShadowTenantShadowSource = ["ShadowTenant", "ShadowSource"];

    private static readonly string[] s_namesShadowTenantShadowSourceShadowKindShadowLocalId =
    [
        "ShadowTenant", "ShadowSource", "ShadowKind", "ShadowLocalId",
    ];

    private static readonly string[] s_namesShadowToKindShadowToLocalId = ["ShadowToKind", "ShadowToLocalId"];
    private static readonly string[] s_namesStorageId = ["StorageId"];
    private static readonly string[] s_namesTargetId = ["TargetId"];
    private static readonly string[] s_namesTenantIdSourceId = ["TenantId", "SourceId"];
    private static readonly string[] s_namesTenantIdSourceIdKindLocalId = ["TenantId", "SourceId", "Kind", "LocalId"];
    private static readonly string[] s_namesToStorageId = ["ToStorageId"];
    private static readonly string[] s_namesUserId = ["UserId"];

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Source_CreationProvenance_DistinguishesExplicitDataDefaultsGenerationAndStructuralRoles(
        bool defaultedData
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model =>
        {
            MappingDefinitions.ConfigureBasic(model);
            if (defaultedData)
            {
                model
                    .Entity<BasicEdge>()
                    .Property(row => row.Note)
                    .HasDefaultValue("host-note");
            }

            model
                .Entity<BasicEdge>()
                .Property<long>("HostDefault")
                .HasDefaultValue(9L);

            model
                .Entity<BasicEdge>()
                .Property<long>("Computed")
                .HasComputedColumnSql("1");

            model
                .Entity<BasicEdge>()
                .Property<long>("RequiredInput")
                .ValueGeneratedNever();

            model.HasGraph<BasicGraph>(graph => graph.Edges<BasicEdge>(edge => edge
                .HasData(new GraphData<string?>("provenance"), data => data.Value(row => row.Note))));
        });

        // Act
        var source = OfflineModelFixture.Source<BasicEdge>(OfflineModelFixture.Descriptor<BasicGraph>(context));
        var provenance = source.CreationProperties.ToDictionary(
            property => property.Property.Name,
            property => property.ValueSource,
            StringComparer.Ordinal);

        // Assert
        Assert.Equal(GraphCreationValueSource.Data, provenance["Note"]);
        Assert.Equal(GraphCreationValueSource.HostDefault, provenance["HostDefault"]);
        Assert.Equal(GraphCreationValueSource.HostDefault, provenance["BinaryPayload"]);
        Assert.Equal(GraphCreationValueSource.Generated, provenance["Computed"]);
        Assert.Equal(GraphCreationValueSource.Generated, provenance["StorageId"]);
        Assert.Equal(GraphCreationValueSource.Required, provenance["RequiredInput"]);
        Assert.All(
            s_namesGraphIdFromIdToId,
            name =>
                Assert.Equal(GraphCreationValueSource.StructuralRole, provenance[name]));

        Assert.True(source.Metadata.FindProperty("Note")!.IsNullable);
        Assert.Equal(
            defaultedData
                ? "host-note"
                : null,
            source.Metadata
                .FindProperty("Note")!
                .GetDefaultValue());

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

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
    public void Get_CallerArrayMutationAfterModelCreation_CannotChangeTheCachedConstantSnapshot()
    {
        // Arrange
        byte[] callerValue = [1, 2, 3];
        byte[] expected = [1, 2, 3];
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model =>
        {
            MappingDefinitions.ConfigureBasic(model);
            model
                .Entity<BasicEdge>()
                .Property(row => row.BinaryPayload)
                .HasColumnType("varbinary(128)")
                .HasMaxLength(128);

            model.HasGraph<BasicGraph>(graph => graph.Edges<BasicEdge>(edge => edge
                .HasData(
                    new GraphData<byte[]?>("binary-constant"),
                    data => data
                        .SetConstant(row => row.BinaryPayload, callerValue))));
        });

        var descriptor = OfflineModelFixture.Descriptor<BasicGraph>(context);
        var initialManifest = context.Model.FindAnnotation("Doka:Graph:Manifest")!.Value;

        // Act
        callerValue[0] = 99;
        var cached = GraphModelMapping.Get(context.Model, typeof(BasicGraph));
        var constant = OfflineModelFixture
            .Source<BasicEdge>(cached)
            .Roles
            .Single(role =>
                role is { Kind: GraphRoleKind.DataAssignment, Name: "binary-constant" })
            .Constant!;

        // Assert
        Assert.Same(descriptor, cached);
        Assert.Equal(expected, Assert.IsType<byte[]>(constant.Value));
        Assert.Equal(initialManifest, context.Model.FindAnnotation("Doka:Graph:Manifest")!.Value);
        Assert.Contains(
            Convert.ToBase64String(expected),
            Assert.IsType<string>(initialManifest),
            StringComparison.Ordinal);

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Theory]
    [InlineData(GraphKind.Directed)]
    [InlineData(GraphKind.Undirected)]
    [InlineData(GraphKind.Mixed)]
    public void Graph_SimpleOwnerComponents_KeepCanonicalPathsThroughReorderedAndRenamedParts(
        GraphKind kind
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => MappingDefinitions.ConfigureSimpleOwners(model, kind));
        var accessType = kind switch
        {
            GraphKind.Directed => typeof(OwnerDirectedGraph),
            GraphKind.Undirected => typeof(OwnerUndirectedGraph),
            _ => typeof(OwnerMixedGraph),
        };

        // Act
        _ = kind switch
        {
            GraphKind.Directed => (object)context.Graph<OwnerDirectedGraph>(),
            GraphKind.Undirected => context.Graph<OwnerUndirectedGraph>(),
            _ => context.Graph<OwnerMixedGraph>(),
        };

        var descriptor = GraphModelMapping.Get(context.Model, accessType);
        var window = OfflineModelFixture.Source<OwnerWindow>(descriptor);
        var binding = window.Roles.Single(role => role.Kind == GraphRoleKind.WindowEdgeOwner)
            .KeyBinding!;

        var read = (Func<OwnerWindow, SimpleEdgeKey<ResourceKey>>)binding.Read!.Compile();
        var direction = kind == GraphKind.Undirected
            ? EdgeKind.Undirected
            : EdgeKind.Directed;

        var key = read(
            new OwnerWindow
            {
                Kind = 7,
                FromLocalId = 11,
                TargetKind = 9,
                ToLocalId = 13,
                Direction = direction,
            });

        // Assert
        Assert.Equal(
            s_namesFirstKindSecondLocalIdKindFirstLocalIdSecondKind,
            binding.CanonicalPaths.Select(path => string.Join(".", path)));

        Assert.Equal(
            s_namesKindToLocalIdDirectionFromLocalIdTargetKind,
            binding.Properties.Select(property => property.Name));

        Assert.Equal(new ResourceKey(7, 11), key.First);
        Assert.Equal(new ResourceKey(9, 13), key.Second);
        Assert.Equal(direction, key.Kind);
        Assert.NotEqual((byte)direction, key.First.Kind);
        Assert.Equal(
            "Direction",
            binding.Properties.Single(property => property.Name == "Direction")
                .Name);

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

    [Fact]
    public void AddRange_AGlobalHostProjection_CanBeSharedByParticipationRowsInTwoGraphs()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(MappingDefinitions.ConfigureFamily);
        var user = new FamilyUser
        {
            Id = new PersonId(Guid.NewGuid()),
            DisplayName = "Shared host user",
        };

        var firstFamily = new FamilyId(Guid.NewGuid());
        var secondFamily = new FamilyId(Guid.NewGuid());
        var first = new FamilyMember
        {
            FamilyTreeId = firstFamily,
            UserId = user.Id,
            User = user,
        };

        var second = new FamilyMember
        {
            FamilyTreeId = secondFamily,
            UserId = user.Id,
            User = user,
        };

        // Act
        context.AddRange(first, second);
        var descriptor = OfflineModelFixture.Descriptor<FamilyGraph>(context);
        var participation = OfflineModelFixture.Source<FamilyMember>(descriptor);
        var projection = participation
            .Metadata
            .GetForeignKeys()
            .Single(key =>
                key.PrincipalEntityType.ClrType == typeof(FamilyUser));

        // Assert
        Assert.Equal(
            2,
            context
                .ChangeTracker
                .Entries<FamilyMember>()
                .Count());

        Assert.Single(context.ChangeTracker.Entries<FamilyUser>());
        Assert.NotEqual(first.FamilyTreeId, second.FamilyTreeId);
        Assert.Same(first.User, second.User);
        Assert.Equal(s_namesUserId, projection.Properties.Select(property => property.Name));
        Assert.Equal(s_namesId, projection.PrincipalKey.Properties.Select(property => property.Name));
        Assert.Contains(
            participation.Roles,
            role => role.Kind == GraphRoleKind.EntityProjection
                && role.ValueType == typeof(FamilyUser));

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public void Descriptor_ComponentOwnerRoles_PreserveNativeNodeEdgeAndRuleTuples()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(MappingDefinitions.ConfigureComponentOwners);

        // Act
        var descriptor = OfflineModelFixture.Descriptor<ComponentOwnerGraph>(context);
        var window = descriptor.Sources.Single(source => source.Metadata.ClrType == typeof(ComponentWindow)
            && source.Roles.Any(role => role.Kind == GraphRoleKind.WindowNodeOwner));

        var edgeWindow = descriptor.Sources.Single(source => source.Metadata.ClrType == typeof(ComponentWindow)
            && source.Roles.Any(role => role.Kind == GraphRoleKind.WindowEdgeOwner));

        var rule = descriptor.Sources.Single(source => source.Metadata.ClrType == typeof(ComponentRule)
            && source.Roles.Any(role => role.Kind == GraphRoleKind.RecurrenceEdgeOwner));

        var nodeRule = descriptor.Sources.Single(source => source.Metadata.ClrType == typeof(ComponentRule)
            && source.Roles.Any(role => role.Kind == GraphRoleKind.RecurrenceNodeOwner));

        var exception = OfflineModelFixture.Source<ComponentExclusion>(descriptor);
        var duration = OfflineModelFixture.Source<ComponentDuration>(descriptor);

        // Assert
        Assert.Equal(s_namesTenantIdSourceId, window.GraphKey!.Properties.Select(property => property.Name));
        Assert.Equal(
            s_namesKindLocalId,
            window
                .Roles
                .Single(role =>
                    role.Kind == GraphRoleKind.WindowNodeOwner)
                .Properties
                .Select(property => property.Name));

        Assert.Equal(
            s_namesKindLocalId,
            edgeWindow
                .Roles
                .Single(role =>
                    role.Kind == GraphRoleKind.WindowEdgeOwner)
                .Properties
                .Select(property => property.Name));

        Assert.Equal(
            s_namesKindLocalId,
            nodeRule
                .Roles
                .Single(role =>
                    role.Kind == GraphRoleKind.RecurrenceNodeOwner)
                .Properties
                .Select(property => property.Name));

        Assert.Equal(
            s_namesKindLocalId,
            rule
                .Roles
                .Single(role =>
                    role.Kind == GraphRoleKind.RecurrenceEdgeOwner)
                .Properties
                .Select(property => property.Name));

        Assert.Equal(
            s_namesRuleKindRuleLocalId,
            rule
                .Roles
                .Single(role =>
                    role.Kind == GraphRoleKind.RecurrenceRuleKey)
                .Properties
                .Select(property => property.Name));

        Assert.Equal(
            s_namesKindLocalId,
            exception
                .Roles
                .Single(role =>
                    role.Kind == GraphRoleKind.WindowRuleOwner)
                .Properties
                .Select(property => property.Name));

        Assert.Equal(
            s_namesKindLocalId,
            duration
                .Roles
                .Single(role =>
                    role.Kind == GraphRoleKind.DurationEdgeOwner)
                .Properties
                .Select(property => property.Name));

        Assert.Contains(
            exception.Metadata.GetForeignKeys(),
            key => key.PrincipalEntityType == rule.Metadata
                && key
                    .Properties
                    .Select(property => property.Name)
                    .SequenceEqual(s_namesTenantIdSourceIdKindLocalId));
    }

    [Fact]
    public void Descriptor_PublicMapping_BindsEachDefinitionAndPreservesStructuralRules()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create();

        // Act
        var family = OfflineModelFixture.Descriptor<FamilyGraph>(context);
        var scim = OfflineModelFixture.Descriptor<ScimGraph>(context);
        var mixed = OfflineModelFixture.Descriptor<MixedGraph>(context);
        var fixedGraph = context.Graph<FixedGraph>();
        var fixedDescriptor = OfflineModelFixture.Descriptor<FixedGraph>(context);

        var fixedReference = fixedGraph.InGraph(new FamilyId(Guid.Empty))
            .Reference;

        // Assert
        Assert.Equal("family", family.Identity);
        Assert.Equal(GraphKind.Directed, family.Kind);
        Assert.False(family.IsMultigraph);
        Assert.Equal(typeof(SimpleEdgeKey<PersonId>), family.EdgeKeyType);
        Assert.True(
            OfflineModelFixture.Source<FamilyTree>(family)
                .GraphOwned);

        Assert.True(scim.IsMultigraph);
        Assert.Equal(typeof(MembershipId), scim.EdgeKeyType);
        Assert.Equal(GraphKind.Mixed, mixed.Kind);
        Assert.True(mixed.AllowSelfEdges);
        Assert.Equal(new FamilyId(Guid.Empty), fixedDescriptor.FixedInstanceKey?.UntypedValue);
        Assert.Equal(
            new FamilyId(Guid.Empty),
            fixedReference.Key);

        Assert.All(fixedDescriptor.Sources, source => Assert.Null(source.GraphKey));
        Assert.DoesNotContain(fixedDescriptor.Sources, source => source.Kind == GraphSourceKind.Instance);
        Assert.Equal(
            ConnectionState.Closed,
            context.Database.GetDbConnection()
                .State);
    }

    /// <summary>A fixed instance mapping rejects a different caller-supplied graph key without IO.</summary>
    [Fact]
    public void InGraph_FixedMapping_RejectsAnUnrelatedInstanceKey()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create();
        var access = context.Graph<FixedGraph>();
        var unrelated = new FamilyId(Guid.NewGuid());

        // Act
        var failure = Record.Exception(() => access.InGraph(unrelated));

        // Assert
        Assert.IsType<ArgumentException>(failure);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public void Descriptor_CompositeIdentityNavigationAndProjection_KeepCompleteNativeComponentOrder()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create();

        // Act
        var scim = OfflineModelFixture.Descriptor<ScimGraph>(context);
        var instance = OfflineModelFixture.Source<SourceScope>(scim);
        var node = OfflineModelFixture.Source<ResourceRow>(scim);
        var edge = OfflineModelFixture.Source<MembershipRow>(scim);
        var family = OfflineModelFixture.Descriptor<FamilyGraph>(context);
        var readSource = (Func<MembershipRow, ResourceKey>)edge.SourceKey!.Read!.Compile();
        var readTarget = (Func<MembershipRow, ResourceKey>)edge.TargetKey!.Read!.Compile();
        var row = new MembershipRow
        {
            MemberKind = 2,
            MemberLocalId = 17,
            GroupKind = 1,
            GroupLocalId = 23,
            Member = new ResourceRow
            {
                Kind = 2,
                LocalId = 17,
            },
            Group = new ResourceRow
            {
                Kind = 1,
                LocalId = 23,
            },
        };

        // Assert
        Assert.Equal(typeof(ScopeKey), scim.GraphKeyType);
        Assert.Equal(typeof(ResourceKey), scim.NodeKeyType);
        Assert.Equal(s_namesTenantIdSourceId, instance.GraphKey!.Properties.Select(value => value.Name));
        Assert.Equal(s_namesKindLocalId, node.Key!.Properties.Select(value => value.Name));
        Assert.Equal(
            s_namesMemberKindMemberLocalId,
            edge.SourceKey!.Properties.Select(value => value.Name));

        Assert.Equal(
            s_namesGroupKindGroupLocalId,
            edge.TargetKey!.Properties.Select(value => value.Name));

        Assert.Equal("Member", edge.SourceKey.NavigationName);
        Assert.Equal(new ResourceKey(2, 17), readSource(row));
        Assert.Equal(new ResourceKey(1, 23), readTarget(row));
        Assert.Equal(GraphSourceKind.HostNode, node.Kind);
        Assert.Equal(
            GraphSourceKind.Node,
            OfflineModelFixture.Source<FamilyMember>(family)
                .Kind);

        Assert.Contains(
            OfflineModelFixture.Source<FamilyMember>(family)
                .Roles,
            role => role.Kind == GraphRoleKind.EntityProjection && role.ValueType == typeof(FamilyUser));

        Assert.Equal(s_namesKindLocalId, node.Order.Select(value => value.Property.Name));
        Assert.Equal(s_booleanCasesTrueFalse, node.Order.Select(value => value.Descending));
        Assert.NotNull(
            instance.Roles.Single(role => role.Kind == GraphRoleKind.SourceFilter)
                .Expression);
    }

    [Fact]
    public void Descriptor_DataPresence_DefaultsAndHostProofsAreConsumedWithoutOverwritingNativeFacets()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create();

        // Act
        var descriptor = OfflineModelFixture.Descriptor<ScimGraph>(context);
        var edge = OfflineModelFixture.Source<MembershipRow>(descriptor);
        var optional = edge
            .Roles
            .Where(role => role is { Kind: GraphRoleKind.DataAssignment, Name: "optional-relations" })
            .ToArray();

        // Assert
        Assert.Equal(2, optional.Length);
        Assert.All(optional, role => Assert.True(role.Flags.HasFlag(GraphRoleFlags.Optional)));
        Assert.Contains(
            edge.Roles,
            role => role.Kind == GraphRoleKind.Version
                && role.Properties.Single()
                    .Name
                == "Revision");

        Assert.Contains(
            edge.Roles,
            role => role.Kind == GraphRoleKind.Incarnation
                && role.Properties.Single()
                    .Name
                == "Incarnation");

        Assert.True(edge.Metadata.FindProperty("Revision")!.IsConcurrencyToken);
        Assert.Equal(
            "scim",
            edge.Metadata
                .FindProperty("Origin")!
                .GetDefaultValue());

        Assert.Equal(
            500,
            edge.Metadata
                .FindProperty("Note")!
                .GetMaxLength());

        Assert.True(edge.Metadata.FindProperty("Note")!.IsNullable);
        Assert.Contains(
            edge.CreationProperties,
            property => property.Property.Name == "Origin"
                && property.ValueSource == GraphCreationValueSource.Data);

        Assert.Contains(
            edge.CreationProperties,
            property => property.Property.Name == "Id"
                && property.ValueSource == GraphCreationValueSource.StructuralRole);
    }

    /// <summary>Explicit null remains distinguishable from omitted data when reading its value.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GraphRoleAcceptance_OptionalDataValue_PreservesItsExplicitPresence(
        bool specified
    )
    {
        // Arrange
        var input = specified
            ? GraphValue.Specified<string?>(null)
            : GraphValue.Omitted<string?>();

        var value = "unread";

        // Act
        var failure = Record.Exception(() => value = input.Value);

        // Assert
        Assert.Equal(specified, input.IsSpecified);
        if (specified)
        {
            Assert.Null(failure);
            Assert.Null(value);
        }
        else
        {
            Assert.IsType<InvalidOperationException>(failure);
        }
    }

    [Fact]
    public void Descriptor_CostAndDurationHandles_RetainExactTypesSignsFormsAndWriteDestinations()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create();

        // Act
        var descriptor = OfflineModelFixture.Descriptor<RouteGraph>(context);
        var edge = OfflineModelFixture.Source<RouteEdge>(descriptor, GraphSourceKind.Edge);
        var profile = edge.Roles.Single(role => role is { Kind: GraphRoleKind.DurationRead, Name: "profile" });
        var durations = OfflineModelFixture.Source<DurationRow>(descriptor);

        // Assert
        Assert.Contains(
            edge.Roles,
            role => role is { Kind: GraphRoleKind.CostRead, Name: "fare" }
                && role.ValueType == typeof(long)
                && !role.Flags.HasFlag(GraphRoleFlags.Signed));

        Assert.Contains(
            edge.Roles,
            role => role is { Kind: GraphRoleKind.CostRead, Name: "balance" }
                && role.ValueType == typeof(decimal)
                && role.Flags.HasFlag(GraphRoleFlags.Signed));

        Assert.Equal(
            1L,
            edge.Roles.Single(role => role is { Kind: GraphRoleKind.CostRead, Name: "hop" })
                .Constant!.Value);

        Assert.Contains(
            edge.Roles,
            role => role is { Kind: GraphRoleKind.CostWrite, Name: "fare" }
                && role.Properties.Single()
                    .Name
                == "Fare");

        Assert.Equal(
            TimeSpan.Zero,
            edge.Roles.Single(role => role.Kind == GraphRoleKind.DurationConstant)
                .Constant!.Value);

        Assert.Contains(
            edge.Roles,
            role => role.Kind == GraphRoleKind.DurationWrite
                && role.Properties.Single()
                    .Name
                == "FixedDuration");

        Assert.True(profile.Flags.HasFlag(GraphRoleFlags.Multiple));
        Assert.True(profile.Flags.HasFlag(GraphRoleFlags.RequireFifo));
        Assert.True(durations.GraphOwned);
        Assert.Equal(
            s_namesEdgeId,
            durations
                .Roles
                .Single(role => role.Kind == GraphRoleKind.DurationEdgeOwner)
                .Properties
                .Select(value => value.Name));

        Assert.Contains(
            durations.Roles,
            role => role.Kind == GraphRoleKind.DurationChange
                && role.Properties.Single()
                    .Name
                == "ChangeTicks");

        Assert.Contains(
            durations.Roles,
            role => role.Kind == GraphRoleKind.DurationElapsed
                && role.Properties.Single()
                    .Name
                == "ElapsedTicks");

        Assert.Contains(
            edge.Roles,
            role => role.Kind == GraphRoleKind.JourneyAvailabilityRule
                && role.Properties.Single()
                    .Name
                == "AvailabilityRule");
    }

    [Fact]
    public void Descriptor_TimeValidityRecurrenceExceptionAnd_TransferFormsSurviveRuntimeFinalization()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create();

        // Act
        var descriptor = OfflineModelFixture.Descriptor<RouteGraph>(context);
        var node = OfflineModelFixture.Source<RouteNode>(descriptor);
        var periodic = OfflineModelFixture.Source<PeriodicRow>(descriptor);
        var calendar = OfflineModelFixture.Source<RouteEdge>(descriptor, GraphSourceKind.Recurrence);
        var exception = OfflineModelFixture.Source<RuleExclusion>(descriptor);
        var read = (Expression<Func<PeriodicRow, GraphRecurrence>>)periodic.Roles
            .Single(role => role.Kind == GraphRoleKind.RecurrenceRead)
            .Expression!;

        var rule = read
            .Compile()(
                new PeriodicRow
                {
                    Period = TimeSpan.FromHours(2),
                    Count = 3,
                });

        // Assert
        Assert.NotNull(descriptor.TimePolicy);
        Assert.Equal(GraphTimePrecision.Microseconds, descriptor.TimePolicy.Precision);
        Assert.Equal(GraphTimePrecisionLoss.Reject, descriptor.TimePolicy.PrecisionLoss);
        Assert.NotNull(descriptor.TimeConverter);
        Assert.False(descriptor.HasOpaqueTimeConverter);
        Assert.Contains(
            node.Roles,
            role => role.Kind == GraphRoleKind.ValidityPresence
                && role.Properties.Single()
                    .Name
                == "HasAvailability");

        Assert.Contains(node.Roles, role => role.Kind == GraphRoleKind.MinimumTransfer);
        Assert.Contains(node.Roles, role => role.Kind == GraphRoleKind.MaximumWait);
        Assert.Equal(
            3,
            Assert.IsType<GraphRecurrence.UtcPeriodic>(rule)
                .Bounds.OccurrenceCount);

        Assert.True(
            periodic
                .Roles
                .Single(role => role.Kind == GraphRoleKind.RecurrenceClear)
                .Flags
                .HasFlag(GraphRoleFlags.DeleteOnClear));

        Assert.Equal(
            false,
            calendar.Roles.Single(role => role.Kind == GraphRoleKind.RecurrenceClear)
                .Constant!.Value);

        Assert.Contains(calendar.Roles, role => role.Kind == GraphRoleKind.SourceFilter);
        Assert.Equal(periodic.Path, exception.OwnerPath);
        Assert.Equal(
            s_namesRuleId,
            exception
                .Roles
                .Single(role => role.Kind == GraphRoleKind.WindowRuleOwner)
                .Properties
                .Select(value => value.Name));

        Assert.Equal(
            "datetime(6)",
            exception.Metadata
                .FindProperty("FromUtc")!
                .GetColumnType());

        Assert.IsType<UtcDateTimeConverter>(
            exception.Metadata
                .FindProperty("FromUtc")!
                .GetTypeMapping()
                .Converter);

        Assert.IsType<DurationTicksConverter>(
            context.Model
                .FindEntityType(typeof(RouteEdge))!
                .FindProperty("FixedDuration")!
                .GetTypeMapping()
                .Converter);
    }

    [Fact]
    public void Descriptor_ShadowFieldAndPrivateFixedProofRoles_KeepNativeAddresses()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create();

        // Act
        var shadow = OfflineModelFixture.Descriptor<ShadowGraph>(context);
        var node = OfflineModelFixture.Source<ShadowNode>(shadow);
        var fixedGraph = OfflineModelFixture.Descriptor<FixedGraph>(context);
        var facts = fixedGraph.NativeFacts!;
        var nodeProof = context
            .Model
            .GetEntityTypes()
            .Single(entity => entity.GetTableName() == "FixedNodeProofs");

        var instanceProof = context
            .Model
            .GetEntityTypes()
            .Single(entity => entity.GetTableName() == "FixedInstanceProofs");

        // Assert
        Assert.True(
            node.GraphKey!.Properties.Single()
                .IsShadow);

        Assert.True(
            node.Key!.Properties.Single()
                .IsField);

        Assert.Equal(
            "_nodeCode",
            node.Key.Properties.Single()
                .Name);

        Assert.Null(node.Metadata.FindProperty("NodeCdoe"));
        Assert.Equal("FixedInstanceProofs", fixedGraph.PrivateInstanceProofs!.TableName);
        Assert.Equal(
            "FixedNodeProofs",
            OfflineModelFixture.Source<FixedNode>(fixedGraph)
                .PrivateProofs!.TableName);

        Assert.Equal(typeof(Guid), facts.FixedInstanceKey!.ProviderClrType);
        Assert.IsType<FamilyIdConverter>(facts.FixedInstanceKey.Converter);
        Assert.Equal(
            s_namesGraphAddress0OwnerAddress0,
            nodeProof
                .FindPrimaryKey()!
                .Properties
                .Select(property => property.Name));

        Assert.Equal(
            s_namesGraphAddress0,
            instanceProof
                .FindPrimaryKey()!
                .Properties
                .Select(property => property.Name));

        Assert.IsType<FamilyIdConverter>(
            nodeProof
                .FindProperty("GraphAddress0")!
                .GetTypeMapping()
                .Converter);

        Assert.Equal(typeof(long), nodeProof.FindProperty("OwnerAddress0")!.ClrType);
        Assert.Equal(ValueGenerated.Never, instanceProof.FindProperty("PrivateVersion")!.ValueGenerated);
        Assert.Null(
            instanceProof
                .FindProperty("PrivateVersion")!
                .GetDefaultValueSql());

        Assert.Contains(
            facts.Properties,
            property => property is { TableName: "FixedNodeProofs", PropertyName: "GraphAddress0" }
                && property.ProviderClrType == typeof(Guid));

        Assert.Contains(
            shadow.IntegrityObligations,
            obligation =>
                obligation == GraphSchemaIntegrityObligation.UndirectedSimpleIdentity);
    }
}
