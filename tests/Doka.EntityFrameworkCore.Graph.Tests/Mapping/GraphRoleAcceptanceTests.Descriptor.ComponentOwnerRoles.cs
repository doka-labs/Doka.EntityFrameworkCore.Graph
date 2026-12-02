namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphRoleAcceptanceTests
{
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
}
