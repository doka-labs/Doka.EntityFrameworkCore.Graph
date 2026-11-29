namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed class GraphIndexAcceptanceTests
{
    // WHY: These finite name/key inputs are only read or copied; reuse their arrays across cases.
    private static readonly string[] s_namesFirstSecondKind = ["First", "Second", "Kind"];
    private static readonly string[] s_namesFromId = ["FromId"];
    private static readonly string[] s_namesFromStorageId = ["FromStorageId"];
    private static readonly string[] s_namesGraphIdEdgeIdFromUtc = ["GraphId", "EdgeId", "FromUtc"];
    private static readonly string[] s_namesGraphIdFromId = ["GraphId", "FromId"];
    private static readonly string[] s_namesGraphIdFromIdToId = ["GraphId", "FromId", "ToId"];
    private static readonly string[] s_namesGraphIdId = ["GraphId", "Id"];
    private static readonly string[] s_namesGraphIdRankId = ["GraphId", "Rank", "Id"];
    private static readonly string[] s_namesGraphIdRuleIdFromUtc = ["GraphId", "RuleId", "FromUtc"];
    private static readonly string[] s_namesGraphIdToId = ["GraphId", "ToId"];
    private static readonly string[] s_namesGraphIdToIdFromId = ["GraphId", "ToId", "FromId"];
    private static readonly string[] s_namesNote = ["Note"];

    private static readonly string[] s_namesTenantIdSourceIdFirstSecondKind =
    [
        "TenantId", "SourceId", "First", "Second", "Kind",
    ];

    private static readonly string[] s_namesTenantIdSourceIdFromStorageId = ["TenantId", "SourceId", "FromStorageId"];

    private static readonly string[] s_namesTenantIdSourceIdKindFromLocalIdTargetKindToLocalId =
    [
        "TenantId", "SourceId", "Kind", "FromLocalId", "TargetKind", "ToLocalId",
    ];

    private static readonly string[] s_namesTenantIdSourceIdPublicId = ["TenantId", "SourceId", "PublicId"];
    private static readonly string[] s_namesTenantIdSourceIdStorageId = ["TenantId", "SourceId", "StorageId"];
    private static readonly string[] s_namesTenantIdSourceIdToStorageId = ["TenantId", "SourceId", "ToStorageId"];
    private static readonly string[] s_namesToStorageId = ["ToStorageId"];

    private readonly ITestOutputHelper _output;

    public GraphIndexAcceptanceTests(
        ITestOutputHelper output
    )
    {
        _output = output;
    }

    /// <summary>Retains only qualified complete access paths without losing shorter eligible purposes.</summary>
    /// <param name="scenario">The independently specified coverage boundary.</param>
    /// <param name="expected">The stable selected purpose positions.</param>
    [Theory]
    [InlineData("left-prefix", new[] { 1, 2 })]
    [InlineData("ineligible-longer", new[] { 0, 2 })]
    [InlineData("different-order", new[] { 0, 1 })]
    [InlineData("equal-duplicates", new[] { 0 })]
    public void Covers_ResultLookup_CoverPreservesNativeEligibilityAndColumnOrder(
        string scenario,
        int[] expected
    )
    {
        // Arrange
        IReadOnlyList<IReadOnlyList<string>> tuples = scenario switch
        {
            "different-order" => [["S0", "T0"], ["T0", "S0", "O0"]],
            "equal-duplicates" => [["K0"], ["K0"]],
            _ => [["S0", "T0"], ["S0", "T0", "O0", "K0"], ["K0"]],
        };

        bool[] eligible = scenario switch
        {
            "ineligible-longer" => [true, false, true],
            "different-order" or "equal-duplicates" => [true, true],
            _ => [true, true, true],
        };

        // Act
        var selected = GraphResultLookupLayout.Covers(tuples, eligible);

        // Assert
        Assert.Equal(expected, selected);
    }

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

    private static void ConfigureOptionalOrder(
        ModelBuilder model,
        string storeType,
        bool filtered
    )
    {
        var entity = model
            .Entity<OptionalOrderNode>()
            .ToTable("OptionalOrderNodes")
            .UseStorageEngine("InnoDB");

        entity.HasKey(row => row.StorageId);
        entity
            .Property(row => row.StorageId)
            .ValueGeneratedNever();

        entity
            .Property(row => row.Key)
            .IsRequired()
            .HasColumnType(storeType);

        model.HasGraph<OptionalOrderGraph>(graph =>
        {
            graph
                .FixedInstance(7L)
                .IsDirected();

            graph.Nodes<OptionalOrderNode>(node =>
            {
                node.HasNodeKey(row => row.Key);

                if (filtered)
                {
                    node.WhereSource(row => row.StorageId > 0);
                }
            });
        });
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

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GraphIndexAcceptance_NativeCollation_IsCapturedAndIncompatibleEndpointEqualityIsRejected(
        bool incompatible
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model =>
        {
            model
                .Entity<TextNode>()
                .ToTable("TextNodes")
                .UseStorageEngine("InnoDB")
                .HasKey(row => row.StorageId);

            model
                .Entity<TextEdge>()
                .ToTable("TextEdges")
                .UseStorageEngine("InnoDB")
                .HasKey(row => row.StorageId);

            model
                .Entity<TextNode>()
                .Property(row => row.Id)
                .IsRequired()
                .HasMaxLength(64)
                .UseCollation("utf8mb4_unicode_ci");

            model
                .Entity<TextEdge>()
                .Property(row => row.FromId)
                .IsRequired()
                .HasMaxLength(64)
                .UseCollation(
                    incompatible
                        ? "utf8mb4_bin"
                        : "utf8mb4_unicode_ci");

            model
                .Entity<TextEdge>()
                .Property(row => row.ToId)
                .IsRequired()
                .HasMaxLength(64)
                .UseCollation("utf8mb4_unicode_ci");

            model.HasGraph<TextGraph>(graph =>
            {
                graph
                    .IsDirected()
                    .FixedInstance(Guid.Empty);

                graph.Nodes<TextNode>(node => node.HasNodeKey(row => row.Id));
                graph.Edges<TextEdge>(edge => edge
                    .HasSource(row => row.FromId)
                    .HasTarget(row => row.ToId));
            });
        });

        // Act
        // WHY: Record.Exception invokes this callback synchronously before the captured resource is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var error = Record.Exception(context.Graph<TextGraph>);

        // Assert
        if (incompatible)
        {
            Assert.Equal(
                GraphMappingFailureReason.NativeFacetUnsupported,
                Assert.IsType<GraphMappingException>(error)
                    .Reason);
        }
        else
        {
            Assert.Null(error);
            var descriptor = GraphModelMapping.Get(context.Model, typeof(TextGraph));
            Assert.Equal(
                "utf8mb4_unicode_ci",
                descriptor.NativeFacts!.Properties.Single(property =>
                        property.EntityName == typeof(TextNode).FullName && property.PropertyName == "Id")
                    .Collation);

            Assert.Equal(
                64,
                descriptor.NativeFacts.Properties.Single(property =>
                        property.EntityName == typeof(TextNode).FullName && property.PropertyName == "Id")
                    .MaxLength);
        }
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

    [Fact]
    public void Descriptor_QualifiedHostPaths_AreReusedWithDistinctForwardReverseAndUniqueOrderSuffixes()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model =>
        {
            MappingDefinitions.ConfigureBasicHost(model);
            model
                .Entity<BasicEdge>()
                .HasIndex(
                    row => new
                    {
                        row.GraphId,
                        row.FromId,
                        row.ToId,
                        row.StorageId,
                    },
                    "HostForward")
                .HasDatabaseName("HostForward")
                .HasAnnotation("Host:Documentation", "Host access path");

            model
                .Entity<BasicEdge>()
                .HasIndex(
                    row => new
                    {
                        row.GraphId,
                        row.ToId,
                        row.FromId,
                        row.StorageId,
                    },
                    "HostReverse")
                .HasDatabaseName("HostReverse");

            model
                .Entity<BasicNode>()
                .HasIndex(
                    row => new
                    {
                        row.GraphId,
                        row.Rank,
                        row.Id,
                    },
                    "HostOrder")
                .HasDatabaseName("HostOrder");

            MappingDefinitions.DeclareBasic(model);
        });

        // Act
        var descriptor = OfflineModelFixture.Descriptor<BasicGraph>(context);
        var edge = context.Model.FindEntityType(typeof(BasicEdge))!;
        var node = context.Model.FindEntityType(typeof(BasicNode))!;

        // Assert
        Assert.Contains(
            descriptor.NativeFacts!.Indexes,
            index => index is { Name: "HostForward", SupportsLeftPrefix: true, HasUnsupportedOptions: false });

        Assert.Contains(edge.GetIndexes(), index => index.GetDatabaseName() == "HostForward");
        Assert.Contains(edge.GetIndexes(), index => index.GetDatabaseName() == "HostReverse");
        Assert.DoesNotContain(
            edge.GetIndexes(),
            index => !index.IsUnique
                && (Names(index.Properties)
                        .SequenceEqual(s_namesGraphIdFromIdToId)
                    || Names(index.Properties)
                        .SequenceEqual(s_namesGraphIdToIdFromId)));

        Assert.Single(
            node.GetIndexes(),
            index =>
                Names(index.Properties)
                    .SequenceEqual(s_namesGraphIdRankId));
    }

    [Theory]
    [InlineData("unknown-annotation")]
    [InlineData("filtered")]
    [InlineData("prefix")]
    [InlineData("unknown-engine")]
    public void Descriptor_UnqualifiedNativeFacets_DoNotProveAnOrderedLeftPrefix(
        string variant
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model =>
        {
            MappingDefinitions.ConfigureBasicHost(model);
            var index = model
                .Entity<BasicEdge>()
                .HasIndex(
                    row =>
                        new
                        {
                            row.GraphId,
                            row.FromId,
                            row.ToId,
                            row.StorageId,
                        },
                    "UnqualifiedHostPath")
                .HasDatabaseName("UnqualifiedHostPath");

            switch (variant)
            {
                case "unknown-annotation":
                    index.HasAnnotation("Doka:MySql:FutureIndexMethod", "hash");
                    break;
                case "filtered":
                    index.HasFilter("FromId > 0");
                    break;
                case "prefix":
                    index.HasPrefixLength(4, 0, 0, 0);
                    break;
                case "unknown-engine":
                    model
                        .Entity<BasicEdge>()
                        .UseStorageEngine("UnqualifiedEngine");

                    break;
            }

            MappingDefinitions.DeclareBasic(model);
        });

        // Act
        var descriptor = OfflineModelFixture.Descriptor<BasicGraph>(context);
        var native = descriptor.NativeFacts!.Indexes.Single(index => index.Name == "UnqualifiedHostPath");
        var edge = context.Model.FindEntityType(typeof(BasicEdge))!;

        // Assert
        Assert.False(native.SupportsLeftPrefix);
        Assert.NotNull(native.Reason);
        var replacements = edge
            .GetIndexes()
            .Where(index =>
                Names(index.Properties)
                    .SequenceEqual(s_namesGraphIdFromIdToId))
            .ToArray();

        Assert.NotEmpty(replacements);
        if (variant == "unknown-engine")
        {
            Assert.Contains(
                GraphSchemaIntegrityObligation.NativeAccessPathQualification,
                descriptor.IntegrityObligations);
        }
        else
        {
            Assert.Contains(
                descriptor.NativeFacts.Indexes,
                index => replacements.Any(replacement =>
                        index.Name == replacement.Name || index.Name == replacement.GetDatabaseName())
                    && index is { SupportsLeftPrefix: true, HasPrefixLengths: false, HasUnsupportedOptions: false });
        }

        Assert.Contains(edge.GetIndexes(), index => index.GetDatabaseName() == "UnqualifiedHostPath");
    }

    [Fact]
    public void Descriptor_FilteredParticipation_DoesNotAddUnconditionalHostIdentityConstraints()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model =>
        {
            MappingDefinitions.ConfigureBasic(model);
            model.HasGraph<BasicGraph>(graph => graph.Nodes<BasicNode>(node => node.WhereSource(row => row.IsActive)));
        });

        // Act
        var descriptor = OfflineModelFixture.Descriptor<BasicGraph>(context);
        var node = context.Model.FindEntityType(typeof(BasicNode))!;
        var edge = context.Model.FindEntityType(typeof(BasicEdge))!;

        // Assert
        Assert.DoesNotContain(
            node.GetKeys(),
            key =>
                Names(key.Properties)
                    .SequenceEqual(s_namesGraphIdId));

        Assert.DoesNotContain(
            node.GetIndexes(),
            index => index.IsUnique
                && Names(index.Properties)
                    .SequenceEqual(s_namesGraphIdId));

        Assert.DoesNotContain(edge.GetForeignKeys(), key => key.PrincipalEntityType == node);
        Assert.Contains(GraphSchemaIntegrityObligation.FilteredSourceIdentity, descriptor.IntegrityObligations);
        Assert.Contains(GraphSchemaIntegrityObligation.ParticipationEndpointIntegrity, descriptor.IntegrityObligations);
    }

    [Fact]
    public void Reconcile_Reconciliation_RemovesOnlyUnchangedGraphObjectsAndRetainsAdoptedRenamedAndChangedIndexes()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(MappingDefinitions.ConfigureBasic);
        var model = new ModelBuilder(
            context
                .GetService<IConventionSetBuilder>()
                .CreateConventionSet());

        MappingDefinitions.ConfigureBasic(model);
        model
            .Entity<BasicNode>()
            .HasIndex(row => row.TenantId, "HostTenant")
            .HasDatabaseName("HostTenant");

        var policy = context
            .GetService<IEnumerable<IGraphProviderModelPolicy>>()
            .Single();

        var definition = GraphModelCompiler
            .Bind(
                (IConventionModel)model.Model,
                GraphDeclarationStore.Get(model.Model))
            .Single();

        var plan = GraphIndexPlanner.Plan(definition, policy);
        var nodeEntity = ((IConventionModel)model.Model).FindEntityType(typeof(BasicNode))!;
        plan = plan with
        {
            Indexes = plan
                .Indexes
                .Append(
                    new GraphIndexRequirement(
                        nodeEntity,
                        [nodeEntity.FindProperty("Rank")!],
                        [false],
                        false,
                        true,
                        "LifecycleControl"))
                .ToArray(),
        };

        GraphConstraintReconciler.Reconcile(plan);
        GraphIndexReconciler.Reconcile(plan);
        var ownership = GraphIndexOwnership.For((IConventionModel)model.Model);
        var owned = ownership
            .Indexes
            .Select(item => item.Index)
            .ToArray();

        var adopted = owned[0];
        var renamed = owned[1];
        var changed = owned[2];
        model
            .Entity(adopted.DeclaringEntityType.ClrType)
            .HasIndex(
                Names(adopted.Properties)

                    // WHY: Keep this eager materialization explicit instead of using a spread.
                    // ReSharper disable once UseCollectionExpression
                    .ToArray(),
                adopted.Name!);

        renamed.SetDatabaseName("HostRenamedGraphIndex");
        changed.SetAnnotation("Host:Retain", "required", fromDataAnnotation: true);
        var disposable = owned
            .Skip(3)
            .ToArray();

        // Act
        GraphIndexReconciler.Reconcile(plan with { Indexes = [] });
        GraphIndexReconciler.Reconcile(plan with { Indexes = [] });

        // Assert
        Assert.True(owned.Length >= 4);
        Assert.True(adopted.IsInModel);
        Assert.True(renamed.IsInModel);
        Assert.True(changed.IsInModel);
        Assert.Equal("HostRenamedGraphIndex", renamed.GetDatabaseName());
        Assert.Equal("required", changed.FindAnnotation("Host:Retain")!.Value);
        Assert.All(disposable, index => Assert.False(index.IsInModel));
        Assert.NotNull(
            model.Model
                .FindEntityType(typeof(BasicNode))!
                .FindIndex("HostTenant"));
    }

    [Fact]
    public void GenerateCreateScript_ActiveTemporalOwnerPathsAndNativeDdl_AreCreatedWithoutDatabaseIo()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create();

        // Act
        var ddl = context.Database.GenerateCreateScript();
        var model = context.Model;
        _output.WriteLine(ddl);

        // Assert
        Assert.Contains("CREATE TABLE `FixedInstanceProofs`", ddl, StringComparison.Ordinal);
        Assert.Contains("CREATE TABLE `FixedNodeProofs`", ddl, StringComparison.Ordinal);
        Assert.Contains("FOREIGN KEY", ddl, StringComparison.Ordinal);
        Assert.Contains("datetime(6)", ddl, StringComparison.Ordinal);
        Assert.Matches(@"ENGINE\s*=\s*InnoDB", ddl);
        Assert.Contains("FOREIGN KEY (`GraphId`, `FromId`)", ddl, StringComparison.Ordinal);
        Assert.Contains(
            model
                .FindEntityType(typeof(EdgeWindow))!
                .GetIndexes(),
            index =>
                Names(index.Properties)
                    .Take(3)
                    .SequenceEqual(s_namesGraphIdEdgeIdFromUtc));

        Assert.Contains(
            model
                .FindEntityType(typeof(RuleExclusion))!
                .GetIndexes(),
            index =>
                Names(index.Properties)
                    .Take(3)
                    .SequenceEqual(s_namesGraphIdRuleIdFromUtc));

        Assert.Contains(
            model
                .FindEntityType(typeof(DurationRow))!
                .GetIndexes(),
            index =>
                Names(index.Properties)
                    .Take(3)
                    .SequenceEqual(s_namesGraphIdEdgeIdFromUtc));

        Assert.Equal(
            ConnectionState.Closed,
            context.Database.GetDbConnection()
                .State);

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    private static IEnumerable<string> Names(
        IEnumerable<IReadOnlyProperty> properties
    ) => properties.Select(property => property.Name);

    /// <summary>Defines an ordinary order over either a bounded or an explicitly unbounded domain.</summary>
    public sealed class OptionalOrderGraph : GraphAccess<long, string>;

    /// <summary>Separates a finite physical identity from its complete canonical graph coordinate.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class OptionalOrderNode
    {
        /// <summary>Gets or sets the exact physical source identity.</summary>
        public long StorageId { get; set; }

        /// <summary>Gets or sets the complete native canonical identity.</summary>
        public string Key { get; set; } = string.Empty;
    }
}
