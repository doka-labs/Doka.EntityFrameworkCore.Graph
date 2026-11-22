namespace Doka.EntityFrameworkCore.Graph.Tests;

/// <summary>Checks actual auxiliary owner images without fabricating principal populations.</summary>
public sealed class GraphAdmittedSourceLayoutTests
{
    /// <summary>Deep image consumers keep actual source/role/parent identity and only finite address fields.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Select_ActualOpaqueOwnerChain_HasClosedAdmittedLayoutAndFiniteInstalledInventory(
        bool installed
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => Configure(model, installed, complete: false));
        var definition = OfflineModelFixture.Descriptor<ImageGraph>(context);
        var sources = definition
            .Sources
            .Where(source => GraphSourceScope.IsAuxiliary(source.Kind))
            .ToArray();

        // Act
        var layouts = sources
            .Select(source => GraphWorksetDescriptor.AdmittedLayout(
                definition,
                source,
                GraphSourceScope.OwnerRole(source)))
            .ToArray();

        var selected = sources
            .Select(source => GraphSourceScope.RequiresOwnerImage(definition, source))
            .ToArray();

        // Assert
        Assert.Equal(4, sources.Length);
        Assert.All(selected, Assert.True);
        Assert.Contains(sources, source => source.Kind is GraphSourceKind.DurationSection);
        Assert.Contains(sources, source => source.Kind is GraphSourceKind.Recurrence);
        Assert.Contains(layouts, layout => layout.Parent!.Kind is GraphSourceKind.Recurrence);
        Assert.Equal(
            installed
                ? 5
                : 0,
            definition.Workset.InstalledObservedEntities.Count());

        Assert.DoesNotContain(
            definition.Workset.InstalledObservedEntities,
            entity => entity.Name
                == definition.Workset.ObservedEntityName(
                    definition.Sources.Single(source => source.Kind is GraphSourceKind.Edge)
                        .Path));

        foreach (var layout in layouts)
        {
            Assert.Equal(GraphObservedRelationPurpose.Admitted, layout.Purpose);
            Assert.Same(GraphSourceScope.OwnerRole(layout.Source), layout.OwnerRole);
            Assert.Same(
                GraphSourceScope
                    .Resolve(definition, layout.Source)[1],
                layout.Parent);

            Assert.Empty(layout.PrincipalKey);
            Assert.Empty(layout.CanonicalKey);
            Assert.Equal(
                layout.Source.Metadata.FindPrimaryKey()!.Properties,
                layout.PrimaryKey.Select(index => layout.Fields[index].Origin));

            Assert.DoesNotContain(layout.Fields, field => field.Origin.Name is "FromUtc" or "UntilUtc" or "Duration");
            Assert.Throws<GraphMappingException>(() => layout.Endpoint);
            Assert.Throws<GraphMappingException>(() => layout.DependentSource);
            layout.RequireDefinition(definition);

            if (installed)
            {
                var mapped = definition.Workset.InstalledObserved(layout);
                Assert.Null(mapped.PrincipalIndex);
                Assert.Null(mapped.CanonicalIndex);
                Assert.False(mapped.SourceIndex.IsUnique);
                Assert.Single(mapped.Rows.GetIndexes());
                Assert.Equal(
                    layout.Fields.Select(field => field.Carrier.Name),
                    mapped.StoredFields.Select(field => field.GetColumnName()));
            }
        }

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>Complete components do not acquire opaque whole-key image dependencies.</summary>
    [Fact]
    public void Select_CompleteComponentPaths_DoNotSelectUnusedAdmittedTables()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => Configure(model, true, complete: true));
        var definition = OfflineModelFixture.Descriptor<ImageGraph>(context);
        var sources = definition
            .Sources
            .Where(source => GraphSourceScope.IsAuxiliary(source.Kind))
            .ToArray();

        // Act
        var selected = sources
            .Select(source => GraphSourceScope.RequiresOwnerImage(definition, source))
            .ToArray();

        // Assert
        Assert.All(selected, Assert.False);
        Assert.Empty(definition.Workset.InstalledObservedEntities);
        Assert.Contains(
            sources.Select(GraphSourceScope.OwnerRole),
            role =>
                role.KeyBinding!.Components.Any(component => component.Path.Count > 0));

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>Named edges and structural roots bypass image-chain traversal without losing source identity.</summary>
    [Fact]
    public void Select_MultigraphAndStructuralSources_HaveNoOpaqueSimpleOwnerImage()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => GraphFeatureOwnerIndexModel.Configure(model, scoped: false));
        var definition = OfflineModelFixture.Descriptor<FeatureGraph>(context);

        // Act
        var selected = definition
            .Sources
            .Select(source => GraphSourceScope.RequiresOwnerImage(definition, source))
            .ToArray();

        // Assert
        Assert.All(selected, Assert.False);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>A real role on another child cannot substitute an admitted child's owner binding.</summary>
    [Fact]
    public void AdmittedLayout_AdmittedFactory_RejectsForeignRoleAndForeignDefinitionWithoutSourceGuessing()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => Configure(model, false, complete: false));
        var definition = OfflineModelFixture.Descriptor<ImageGraph>(context);
        var children = definition
            .Sources
            .Where(source => GraphSourceScope.IsAuxiliary(source.Kind))
            .ToArray();

        var layout = GraphWorksetDescriptor.AdmittedLayout(
            definition,
            children[0],
            GraphSourceScope.OwnerRole(children[0]));

        var other = definition.Rebind(context.Model);

        // Act
        var roleFailure = Record.Exception(() => GraphWorksetDescriptor.AdmittedLayout(
            definition,
            children[0],
            GraphSourceScope.OwnerRole(children[1])));

        var definitionFailure = Record.Exception(() => layout.RequireDefinition(other));
        var sourceFailure = Record.Exception(() => GraphSourceScope.RequiresOwnerImage(
            definition,
            children[0]

                // WHY: Record.Exception invokes this callback synchronously before the captured resource is disposed.
                // ReSharper disable once AccessToDisposedClosure
                .Rebind(context.Model)));

        // Assert
        Assert.IsType<GraphMappingException>(roleFailure);
        Assert.IsType<GraphMappingException>(definitionFailure);
        Assert.IsType<GraphMappingException>(sourceFailure);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>Bound schema selection and immutable purpose selection consume the same declaration shape.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Select_BoundAndRuntimeOwnerImageSelection_HaveIdenticalDeepSourcePaths(
        bool complete
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => Configure(model, false, complete));
        var definition = OfflineModelFixture.Descriptor<ImageGraph>(context);
        var builder = new ModelBuilder(
            context
                .GetService<IConventionSetBuilder>()
                .CreateConventionSet());

        Configure(builder, false, complete);
        var bound = Assert.Single(
            GraphModelCompiler.Bind(
                (IConventionModel)builder.Model,
                GraphDeclarationStore.Get(builder.Model)));

        // Act
        var before = bound
            .Sources
            .Where(source => GraphSourceScope.RequiresOwnerImage(bound, source))
            .Select(source => source.Path)
            .ToArray();

        var after = definition
            .Sources
            .Where(source => GraphSourceScope.RequiresOwnerImage(definition, source))
            .Select(source => source.Path)
            .ToArray();

        // Assert
        Assert.Equal(before, after);
        Assert.Equal(
            complete
                ? 0
                : 4,
            after.Length);

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>Malformed owner cycles fail in the shared resolver before an admitted purpose exists.</summary>
    [Fact]
    public void RequiresOwnerImage_CyclicOwnerMetadata_CannotSelectAnImageOrCreateAPurpose()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => Configure(model, false, complete: false));
        var original = OfflineModelFixture.Descriptor<ImageGraph>(context);
        var source = original.Sources.Single(value => value.Kind is GraphSourceKind.Recurrence);
        var cycle = new GraphSourceDescriptor(
            source.Path,
            source.Metadata,
            source.Kind,
            source.GraphOwned,
            source.Path,
            source.GraphKey,
            source.Key,
            source.SourceKey,
            source.TargetKey,
            source.EdgeKind,
            source.Order,
            source.Roles,
            source.PrivateProofs,
            source.CreationProperties);

        var malformed = new GraphModelDescriptor(
            original.AccessType,
            original.Identity,
            original.Rules,
            original.GraphKeyType,
            original.NodeKeyType,
            original.EdgeKeyType,
            original.FixedInstanceKey,
            original
                .Sources
                .Select(value => ReferenceEquals(value, source)
                    ? cycle
                    : value)
                .ToArray(),
            original.PrivateInstanceProofs,
            original.NativeFacts,
            original.TimePolicy,
            original.TimeConverter,
            original.HasOpaqueTimeConverter,
            original.IntegrityObligations,
            original.Adjacency,
            original.HostReadProofs,
            original.StorageShape,
            original.StorageChecks);

        // Act
        var failure = Record.Exception(() => GraphSourceScope.RequiresOwnerImage(malformed, cycle));

        // Assert
        Assert.Contains(
            "cycle",
            Assert.IsType<GraphMappingException>(failure)
                .Message,
            StringComparison.OrdinalIgnoreCase);

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>An empty declared scope cannot borrow a same-typed source from another definition.</summary>
    [Fact]
    public void RequiresOwnerImage_EmptyBoundScope_RefusesAForeignActualSource()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(MappingDefinitions.ConfigureBasic);
        var builder = new ModelBuilder(
            context
                .GetService<IConventionSetBuilder>()
                .CreateConventionSet());

        Configure(builder, false, complete: false);
        var actual = Assert.Single(
            GraphModelCompiler.Bind(
                (IConventionModel)builder.Model,
                GraphDeclarationStore.Get(builder.Model)));

        var source = actual.Sources.Single(value => value.Kind is GraphSourceKind.Recurrence);
        var empty = new GraphBoundDefinition(
            actual.Declaration,
            actual.GraphKeyType,
            actual.NodeKeyType,
            actual.EdgeKeyType,
            [],
            actual.PrivateInstanceProofs);

        // Act
        var failure = Record.Exception(() => GraphSourceScope.RequiresOwnerImage(empty, source));

        // Assert
        Assert.IsType<GraphMappingException>(failure);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>Declares actual simple-edge auxiliary chains with opaque and complete owner controls.</summary>
    internal static void Configure(
        ModelBuilder model,
        bool installed,
        bool complete
    )
    {
        model
            .Entity<ImageNode>()
            .ToTable("ImageNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<ImageNode>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<ImageEdge>()
            .ToTable("ImageEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<ImageEdge>()
            .Property(row => row.StorageId)
            .ValueGeneratedNever();

        model
            .Entity<ImageEdge>()
            .Property(row => row.Kind)
            .HasConversion<byte>();

        model
            .Entity<ImageWindow>()
            .ToTable("ImageWindows")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<ImageRule>()
            .ToTable("ImageRules")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<ImageExclusion>()
            .ToTable("ImageExceptions")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<ImageDuration>()
            .ToTable("ImageDurations")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<ImageDuration>()
            .Property(row => row.Kind)
            .HasConversion<byte>();

        model
            .Entity<ImageDuration>()
            .Property(row => row.Duration)
            .HasConversion(
                value => value.Ticks,
                value => TimeSpan.FromTicks(value));

        foreach (var type in new[] { typeof(ImageWindow), typeof(ImageRule), typeof(ImageDuration) })
        {
            if (complete)
            {
                model
                    .Entity(type)
                    .Ignore("Owner");

                model
                    .Entity(type)
                    .Property<int>("OwnerFirst");

                model
                    .Entity(type)
                    .Property<int>("OwnerSecond");

                model
                    .Entity(type)
                    .Property<EdgeKind>("OwnerKind")
                    .HasConversion<byte>();
            }
            else
            {
                model
                    .Entity(type)
                    .Property<SimpleEdgeKey<int>>("Owner")
                    .HasConversion(
                        new ValueConverter<SimpleEdgeKey<int>, string>(value => Encode(value), value => Decode(value)))
                    .HasColumnType("varchar(80)")
                    .HasMaxLength(80);
            }
        }

        var shape = GraphKey.Components(
            (SimpleEdgeKey<int> key) => new
            {
                key.First,
                key.Second,
                key.Kind,
            },
            parts => new SimpleEdgeKey<int>(parts.First, parts.Second, parts.Kind));

        model.HasGraph<ImageGraph>(graph =>
        {
            graph
                .IsDirected()
                .FixedInstance(1L);

            graph.HostNodes<ImageNode>(node => node.HasNodeKey(row => row.Id));
            graph.Edges<ImageEdge>(edge => edge
                .HasSource(row => row.From)
                .HasTarget(row => row.To)
                .HasKind(row => row.Kind)
                .Validity(validity => validity
                    .MultipleIntervals()
                    .Intervals<ImageWindow>(window =>
                    {
                        if (complete)
                        {
                            window.HasEdgeKey(
                                shape,
                                row => new
                                {
                                    First = EF.Property<int>(row, "OwnerFirst"),
                                    Second = EF.Property<int>(row, "OwnerSecond"),
                                    Kind = EF.Property<EdgeKind>(row, "OwnerKind"),
                                });
                        }
                        else
                        {
                            window.HasEdgeKey(row => row.Owner);
                        }

                        window.HasWindow(row => row.FromUtc, row => row.UntilUtc);
                    })
                    .Recurring<ImageRule>(rule =>
                    {
                        if (complete)
                        {
                            rule.HasEdgeKey(
                                shape,
                                row => new
                                {
                                    First = EF.Property<int>(row, "OwnerFirst"),
                                    Second = EF.Property<int>(row, "OwnerSecond"),
                                    Kind = EF.Property<EdgeKind>(row, "OwnerKind"),
                                });
                        }
                        else
                        {
                            rule.HasEdgeKey(row => row.Owner);
                        }

                        rule
                            .HasRuleKey(row => row.Id)
                            .OnClearDeleteRow()
                            .Read(row => new GraphRecurrence.UtcPeriodic(
                                new GraphTimeWindow(row.FromUtc, row.UntilUtc),
                                TimeSpan.FromDays(1),
                                new GraphRecurrenceBounds(1, null, null)))
                            .Exceptions<ImageExclusion>(exception => exception
                                .HasRuleKey(row => row.RuleId)
                                .HasWindow(row => row.FromUtc, row => row.UntilUtc));
                    }))
                .Durations(
                    ImageGraph.Travel,
                    duration => duration.Segments<ImageDuration>(section =>
                    {
                        if (complete)
                        {
                            section.HasEdgeKey(
                                shape,
                                row => new
                                {
                                    First = EF.Property<int>(row, "OwnerFirst"),
                                    Second = EF.Property<int>(row, "OwnerSecond"),
                                    Kind = EF.Property<EdgeKind>(row, "OwnerKind"),
                                });
                        }
                        else
                        {
                            section.HasEdgeKey(row => row.Owner);
                        }

                        section
                            .HasWindow(row => row.FromUtc, row => row.UntilUtc)
                            .HasKind(row => row.Kind)
                            .HasBaseDuration(row => row.Duration);
                    })));

            if (installed)
            {
                graph.UseInstalledWorksets("ImageIW");
            }
        });
    }

    /// <summary>Provides an opaque whole-key encoder; metadata never invokes it to invent inverse components.</summary>
    public static string Encode(
        SimpleEdgeKey<int> value
    ) => value.First.ToString(CultureInfo.InvariantCulture)
        + "|"
        + value.Second.ToString(CultureInfo.InvariantCulture)
        + "|"
        + ((int)value.Kind).ToString(CultureInfo.InvariantCulture);

    /// <summary>Restores test data only; image selection uses declared metadata rather than this function.</summary>
    public static SimpleEdgeKey<int> Decode(
        string value
    )
    {
        var parts = value.Split('|');

        return new SimpleEdgeKey<int>(
            int.Parse(parts[0], CultureInfo.InvariantCulture),
            int.Parse(parts[1], CultureInfo.InvariantCulture),
            (EdgeKind)int.Parse(parts[2], CultureInfo.InvariantCulture));
    }

    /// <summary>Declares a simple graph with opaque and complete component owner controls.</summary>
    public sealed class ImageGraph : GraphAccess<long, int>
    {
        /// <summary>Gets the actual duration profile.</summary>
        public static GraphDurations Travel { get; } = new("image");
    }

    /// <summary>Provides mapped node identity.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class ImageNode
    {
        /// <summary>Gets or sets node identity.</summary>
        public int Id { get; set; }
    }

    /// <summary>Provides an actual simple-edge parent with a separate physical locator.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class ImageEdge
    {
        /// <summary>Gets or sets the physical locator.</summary>
        public long StorageId { get; set; }

        /// <summary>Gets or sets source identity.</summary>
        public int From { get; set; }

        /// <summary>Gets or sets target identity.</summary>
        public int To { get; set; }

        /// <summary>Gets or sets structural kind.</summary>
        public EdgeKind Kind { get; set; }
    }

    /// <summary>Provides a real edge-owned window.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class ImageWindow
    {
        /// <summary>Gets or sets the physical locator.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets an opaque edge owner.</summary>
        public SimpleEdgeKey<int> Owner { get; set; }

        /// <summary>Gets or sets inclusive start.</summary>
        public DateTime FromUtc { get; set; }

        /// <summary>Gets or sets exclusive end.</summary>
        public DateTime UntilUtc { get; set; }
    }

    /// <summary>Provides an actual edge-owned recurrence.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class ImageRule
    {
        /// <summary>Gets or sets physical and recurrence identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets an opaque edge owner.</summary>
        public SimpleEdgeKey<int> Owner { get; set; }

        /// <summary>Gets or sets first start.</summary>
        public DateTime FromUtc { get; set; }

        /// <summary>Gets or sets first end.</summary>
        public DateTime UntilUtc { get; set; }
    }

    /// <summary>Provides a deeper child of the declared recurrence.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class ImageExclusion
    {
        /// <summary>Gets or sets physical identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the actual recurrence owner.</summary>
        public long RuleId { get; set; }

        /// <summary>Gets or sets inclusive start.</summary>
        public DateTime FromUtc { get; set; }

        /// <summary>Gets or sets exclusive end.</summary>
        public DateTime UntilUtc { get; set; }
    }

    /// <summary>Provides an actual edge-owned duration child.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class ImageDuration
    {
        /// <summary>Gets or sets physical identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets an opaque edge owner.</summary>
        public SimpleEdgeKey<int> Owner { get; set; }

        /// <summary>Gets or sets inclusive start.</summary>
        public DateTime FromUtc { get; set; }

        /// <summary>Gets or sets exclusive end.</summary>
        public DateTime UntilUtc { get; set; }

        /// <summary>Gets or sets duration kind.</summary>
        public GraphDurationSectionKind Kind { get; set; }

        /// <summary>Gets or sets nonnegative duration.</summary>
        public TimeSpan Duration { get; set; }
    }
}
