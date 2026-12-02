namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphIndexAcceptanceTests
{
    /// <summary>Omits only impossible optional order indexes while preserving the full declared order.</summary>
    /// <param name="storeType">The complete configured native canonical domain.</param>
    /// <param name="indexed">Whether the standard native model profile can index the complete domain.</param>
    [Theory]
    [InlineData("varchar(96)", true)]
    [InlineData("longtext", false)]
    public void Descriptor_OptionalOrderIndexEligibility_PreservesTheCompleteCanonicalDomain(
        string storeType,
        bool indexed
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => ConfigureOptionalOrder(model, storeType, true));

        // Act
        var descriptor = OfflineModelFixture.Descriptor<OptionalOrderGraph>(context);
        var source = OfflineModelFixture.Source<OptionalOrderNode>(descriptor);
        var entity = context
            .GetService<IDesignTimeModel>()
            .Model
            .FindEntityType(typeof(OptionalOrderNode))!;

        var actual = entity
            .GetIndexes()
            .Where(index => index
                .Properties
                .Select(property => property.Name)
                .SequenceEqual(new[] { nameof(OptionalOrderNode.Key) }))
            .ToArray();

        // Assert
        Assert.Equal(
            indexed
                ? 1
                : 0,
            actual.Length);

        Assert.All(actual, index => Assert.False(index.IsUnique));
        Assert.Equal(new[] { nameof(OptionalOrderNode.Key) }, source.Order.Select(order => order.Property.Name));
        Assert.Equal(storeType, source.Key!.Components[0].NativeMapping!.StoreType);
        Assert.Contains(GraphSchemaIntegrityObligation.FilteredSourceIdentity, descriptor.IntegrityObligations);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>Never turns an impossible mandatory canonical uniqueness key into an optional accelerator.</summary>
    [Fact]
    public void Descriptor_UnfilteredUnboundedIdentity_KeepsItsMandatoryNativeUniquenessRequirement()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => ConfigureOptionalOrder(model, "longtext", false));

        // Act
        // WHY: Record.Exception invokes this callback synchronously before the captured resource is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var failure = Record.Exception(() => OfflineModelFixture.Descriptor<OptionalOrderGraph>(context));

        // Assert
        var actual = Assert.IsType<InvalidOperationException>(failure);
        Assert.Contains("bounded store type", actual.Message, StringComparison.Ordinal);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public void Descriptor_InstanceOnlyParticipation_FilterPreventsABlanketOwnedWindowKindCheck()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model =>
        {
            MappingDefinitions.ConfigureSimpleOwners(model, GraphKind.Directed);
            model.HasGraph<OwnerDirectedGraph>(graph => graph.Instances<SourceScope>(instance => instance
                .WhereSource(row => row.IsActive)));
        });

        // Act
        var descriptor = OfflineModelFixture.Descriptor<OwnerDirectedGraph>(context);
        var window = context
            .GetService<IDesignTimeModel>()
            .Model
            .FindEntityType(typeof(OwnerWindow))!;

        // Assert
        Assert.DoesNotContain(
            window.GetCheckConstraints(),
            constraint =>
                constraint.Name is { } name && name.StartsWith("DGCK_", StringComparison.Ordinal));

        Assert.Contains(GraphSchemaIntegrityObligation.OwnerKindIntegrity, descriptor.IntegrityObligations);
        Assert.Single(
            OfflineModelFixture.Source<SourceScope>(descriptor)
                .Roles,
            role => role.Kind == GraphRoleKind.SourceFilter);

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Descriptor_PayloadFulltextIndex_DoesNotDisqualifyGraphAccessPathsEvenWhenThePayloadIsWriteOnlyData(
        bool writeOnlyData
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model =>
        {
            MappingDefinitions.ConfigureBasic(model);
            model
                .Entity<BasicEdge>()
                .HasIndex(row => row.Note, "HostFullTextPayload")
                .HasDatabaseName("HostFullTextPayload")
                .IsFullText();

            if (writeOnlyData)
            {
                model.HasGraph<BasicGraph>(graph => graph.Edges<BasicEdge>(edge => edge
                    .HasData(new GraphData<string?>("write-only-note"), data => data.Value(row => row.Note))));
            }
        });

        // Act
        var descriptor = OfflineModelFixture.Descriptor<BasicGraph>(context);
        var host = context
            .GetService<IDesignTimeModel>()
            .Model
            .FindEntityType(typeof(BasicEdge))!
            .FindIndex("HostFullTextPayload")!;

        // Assert
        Assert.True(Assert.IsType<bool>(host.FindAnnotation("Doka:MySql:FullTextIndex")!.Value));
        Assert.Equal(s_namesNote, Names(host.Properties));
        Assert.False(host.IsUnique);
        Assert.Equal("HostFullTextPayload", host.GetDatabaseName());
        Assert.DoesNotContain(
            GraphSchemaIntegrityObligation.NativeAccessPathQualification,
            descriptor.IntegrityObligations);

        Assert.Contains(
            descriptor.NativeFacts!.Indexes,
            index => index.SupportsLeftPrefix
                && index.EntityName == typeof(BasicEdge).FullName
                && index
                    .Properties
                    .Take(3)
                    .SequenceEqual(s_namesGraphIdFromIdToId));

        Assert.NotNull(
            context.Model
                .FindEntityType(typeof(BasicEdge))!
                .FindIndex("HostFullTextPayload"));

        Assert.Equal(
            writeOnlyData,
            OfflineModelFixture
                .Source<BasicEdge>(descriptor)
                .Roles
                .Any(role =>
                    role is { Kind: GraphRoleKind.DataAssignment, Name: "write-only-note" }));

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public void Descriptor_FinalizedSourceModel_ReleasesTemporarySchemaOwnershipWhileTheModelStaysAlive()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        var field = typeof(GraphIndexOwnership).GetField("s_models", BindingFlags.NonPublic | BindingFlags.Static)!;
        var owners = (ConditionalWeakTable<
            IConventionModel, GraphIndexOwnership.Ownership>)field.GetValue(null)!;

        IConventionModel? source = null;
        var existedBeforeFinalization = false;
        using var context = fixture.Create(
            MappingDefinitions.ConfigureBasic,
            conventions: conventions =>
                conventions.Conventions.Add(provider => new MappingFinalizingProbe(model =>
                {
                    source = model;
                    existedBeforeFinalization = owners.TryGetValue(model, out _);
                })));

        // Act
        _ = OfflineModelFixture.Descriptor<BasicGraph>(context);
        var design = context.GetService<IDesignTimeModel>()
            .Model;

        // Assert
        Assert.True(existedBeforeFinalization);
        Assert.NotNull(source);
        Assert.Same(design, source);
        Assert.False(owners.TryGetValue(source, out _));
        GC.KeepAlive(source);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Theory]
    [InlineData(true, false, true, false)]
    [InlineData(false, true, true, false)]
    [InlineData(false, false, false, false)]
    [InlineData(false, false, true, true)]
    public void Descriptor_SharedFilteredOrHostOwnedWindowTables_DoNotReceiveBlanketFixedKindChecks(
        bool shared,
        bool filtered,
        bool graphOwned,
        bool hostFiltered
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => MappingDefinitions.ConfigureSimpleOwners(
            model,
            GraphKind.Directed,
            shared,
            filtered,
            graphOwned,
            hostFiltered));

        // Act
        var descriptor = OfflineModelFixture.Descriptor<OwnerDirectedGraph>(context);
        var window = context
            .GetService<IDesignTimeModel>()
            .Model
            .FindEntityType(typeof(OwnerWindow))!;

        // Assert
        Assert.DoesNotContain(
            window.GetCheckConstraints(),
            constraint =>
                constraint.Name is { } name && name.StartsWith("DGCK_", StringComparison.Ordinal));

        Assert.Contains(GraphSchemaIntegrityObligation.OwnerKindIntegrity, descriptor.IntegrityObligations);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public void Descriptor_JoinedSimpleWindowAndDurationOwners_KeepCanonicalLookupWithoutFakeStorageFKs()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(MappingDefinitions.ConfigureJoinedEndpoints);

        // Act
        var descriptor = OfflineModelFixture.Descriptor<JoinedSimpleGraph>(context);
        var window = OfflineModelFixture.Source<JoinedWindow>(descriptor);
        var duration = OfflineModelFixture.Source<JoinedDuration>(descriptor);
        var edge = context.Model.FindEntityType(typeof(JoinedEdge))!;

        // Assert
        Assert.Contains(GraphSchemaIntegrityObligation.JoinBackedOwnerIntegrity, descriptor.IntegrityObligations);
        Assert.Equal(
            s_namesFirstSecondKind,
            window
                .Roles
                .Single(role =>
                    role.Kind == GraphRoleKind.WindowEdgeOwner)
                .Properties
                .Select(property => property.Name));

        Assert.Equal(
            s_namesFirstSecondKind,
            duration
                .Roles
                .Single(role =>
                    role.Kind == GraphRoleKind.DurationEdgeOwner)
                .Properties
                .Select(property => property.Name));

        Assert.All(
            new[] { window, duration },
            source =>
            {
                Assert.DoesNotContain(source.Metadata.GetForeignKeys(), key => key.PrincipalEntityType == edge);
                Assert.Contains(
                    source.Metadata.GetIndexes(),
                    index => Names(index.Properties)
                        .Take(5)
                        .SequenceEqual(s_namesTenantIdSourceIdFirstSecondKind));

                Assert.Equal(typeof(Guid), source.Metadata.FindProperty("First")!.ClrType);
                Assert.Equal(typeof(Guid), source.Metadata.FindProperty("Second")!.ClrType);
            });

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public void Descriptor_GlobalIdNavigation_KeepsTheHostFkAndAddsCompleteGraphScopeConstraints()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model =>
        {
            MappingDefinitions.ConfigureBasicHost(model);
            model
                .Entity<BasicNode>()
                .HasKey(row => row.Id);

            model
                .Entity<GlobalEndpointEdge>()
                .ToTable("GlobalEndpointEdges")
                .UseStorageEngine("InnoDB")
                .HasKey(row => row.StorageId);

            model
                .Entity<GlobalEndpointEdge>()
                .HasOne(row => row.Source)
                .WithMany()
                .HasForeignKey(row => row.FromId)
                .OnDelete(DeleteBehavior.Restrict);

            model.HasGraph<BasicGraph>(graph =>
            {
                graph.IsDirected();
                graph.Instances<BasicScope>(instance => instance.HasGraphKey(row => row.Id));
                graph.Nodes<BasicNode>(node => node
                    .HasGraphKey(row => row.GraphId)
                    .HasNodeKey(row => row.Id));

                graph.Edges<GlobalEndpointEdge>(edge => edge
                    .HasGraphKey(row => row.GraphId)
                    .HasSourceReference(row => row.Source)
                    .HasTarget(row => row.ToId));
            });
        });

        // Act
        var descriptor = OfflineModelFixture.Descriptor<BasicGraph>(context);
        var edge = OfflineModelFixture.Source<GlobalEndpointEdge>(descriptor);
        var node = context.Model.FindEntityType(typeof(BasicNode))!;
        var relationships = edge
            .Metadata
            .GetForeignKeys()
            .Where(key => key.PrincipalEntityType == node)
            .ToArray();

        // Assert
        Assert.Equal(3, relationships.Length);
        Assert.Contains(
            relationships,
            key => Names(key.Properties)
                    .SequenceEqual(s_namesFromId)
                && key.PrincipalKey.IsPrimaryKey());

        Assert.Contains(
            relationships,
            key => Names(key.Properties)
                    .SequenceEqual(s_namesGraphIdFromId)
                && Names(key.PrincipalKey.Properties)
                    .SequenceEqual(s_namesGraphIdId));

        Assert.Contains(
            relationships,
            key => Names(key.Properties)
                    .SequenceEqual(s_namesGraphIdToId)
                && Names(key.PrincipalKey.Properties)
                    .SequenceEqual(s_namesGraphIdId));

        Assert.Equal("Source", edge.SourceKey!.NavigationName);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }
}
