namespace Doka.EntityFrameworkCore.Graph.Tests;

/// <summary>Checks finite physical-address metadata without opening a database.</summary>
public sealed class GraphAddressCarrierModelTests
{
    // WHY: These finite name/key inputs are only read or copied; reuse their arrays across cases.
    private static readonly string[] s_namesL0P0P1P2 = ["L0", "P0", "P1", "P2"];
    private static readonly string[] s_namesStorageIdFromIdTo = ["StorageId", "From", "Id", "To"];

    /// <summary>Declares query-only address rows for actual structural and auxiliary sources.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Descriptor_EveryActualPKSource_HasAQueryOnlyAddressRow(
        bool scoped
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => GraphFeatureOwnerIndexModel.Configure(model, scoped));

        // Act
        var definition = OfflineModelFixture.Descriptor<FeatureGraph>(context);
        var rows = definition
            .Sources
            .Where(source => source.Metadata.FindPrimaryKey() is not null)
            .Select(source => (Source: source, Carrier: context.Model.FindEntityType(
                definition.Workset.AddressEntityName(source.Metadata.Name))))
            .ToArray();

        // Assert
        Assert.Contains(rows, row => row.Source.Kind is GraphSourceKind.Instance);
        Assert.Contains(rows, row => row.Source.Kind is GraphSourceKind.Node);
        Assert.Contains(rows, row => row.Source.Kind is GraphSourceKind.Window);
        Assert.Contains(rows, row => row.Source.Kind is GraphSourceKind.Recurrence);
        Assert.Contains(rows, row => row.Source.Kind is GraphSourceKind.DurationSection);
        Assert.All(
            rows,
            row =>
            {
                var carrier = Assert.IsType<IEntityType>(row.Carrier, exactMatch: false);
                Assert.Null(carrier.GetTableName());
                Assert.Null(carrier.GetViewName());
                Assert.Empty(carrier.GetKeys());
                Assert.Empty(carrier.GetForeignKeys());
                Assert.Empty(carrier.GetIndexes());
                Assert.Equal(
                    row.Source.Metadata.FindPrimaryKey()!.Properties.Select(property => property.ClrType),
                    carrier
                        .GetProperties()
                        .Where(property => property.Name.StartsWith('L'))
                        .Select(property => property.ClrType));
            });

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>Preserves the actual source sentinel rather than choosing the carrier CLR default.</summary>
    [Fact]
    public void Descriptor_AddressLocator_KeepsTheActualCustomSentinel()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(ConfigureScalar);

        // Act
        var definition = OfflineModelFixture.Descriptor<AddressGraph>(context);
        var source = definition.Sources.Single(candidate => candidate.Kind is GraphSourceKind.Edge);
        var origin = source.Metadata.FindPrimaryKey()!.Properties.Single();
        var carrier = context.Model.FindEntityType(definition.Workset.AddressEntityName(source.Metadata.Name))!
            .FindProperty("L0")!;

        // Assert
        Assert.Equal(37L, origin.Sentinel);
        Assert.Equal(origin.Sentinel, carrier.Sentinel);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>Limits raw metadata to consumed origins and keeps complete locator order.</summary>
    [Fact]
    public void Descriptor_FiniteAddressFields_PreserveOriginOrderWithoutHostPayload()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(ConfigureScalar);

        // Act
        var definition = OfflineModelFixture.Descriptor<AddressGraph>(context);
        var source = definition.Sources.Single(candidate => candidate.Kind is GraphSourceKind.Edge);
        var fields = GraphWorksetDescriptor.AddressFields(definition, source);
        var node = definition.Sources.Single(candidate => candidate.Kind is GraphSourceKind.HostNode);
        var nodeFields = GraphWorksetDescriptor.AddressFields(definition, node);

        // Assert
        Assert.Equal(s_namesStorageIdFromIdTo, fields.Select(field => field.Origin.Name));
        Assert.Equal(s_namesL0P0P1P2, fields.Select(field => field.Carrier.Name));
        Assert.All(fields, field => Assert.Same(source.Metadata.FindProperty(field.Origin.Name), field.Origin));
        Assert.DoesNotContain(nodeFields, field => field.Origin.Name == nameof(AddressNode.Payload));
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>Unifies actual same-entity source uses without a model-wide field registry.</summary>
    [Fact]
    public void Descriptor_SameEntitySources_ShareTheFiniteCompleteOriginUnion()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model =>
        {
            ConfigureScalar(model);
            model.HasGraph<AddressGraph>(graph => graph.HostNodes<AddressEdge>(node => node.HasNodeKey(row => row.Id)));
        });

        // Act
        var definition = OfflineModelFixture.Descriptor<AddressGraph>(context);
        var sources = definition
            .Sources
            .Where(source => source.Metadata.ClrType == typeof(AddressEdge))
            .ToArray();

        var first = GraphWorksetDescriptor.AddressFields(definition, sources[0]);
        var second = GraphWorksetDescriptor.AddressFields(definition, sources[1]);

        // Assert
        Assert.Equal(2, sources.Length);
        Assert.Equal(first.Select(field => field.Origin), second.Select(field => field.Origin));
        Assert.Equal(first.Select(field => field.Carrier), second.Select(field => field.Carrier));
        Assert.Equal(4, first.Count);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>Keeps principal-row canonical fields out of dependent physical Address metadata.</summary>
    [Fact]
    public void Descriptor_JoinedEndpoints_SelectOnlyActualDependentNativeFields()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => GraphLiteralKeyComponentTests.Configure(model));

        // Act
        var definition = OfflineModelFixture.Descriptor<GraphLiteralKeyComponentTests.LiteralGraph>(context);
        var source = definition.Sources.First(candidate => candidate.Kind is GraphSourceKind.Edge);
        var fields = GraphWorksetDescriptor.AddressFields(definition, source);

        // Assert
        Assert.Equal(GraphEndpointBindingKind.PrincipalJoin, source.SourceKey!.BindingKind);
        Assert.Contains(fields, field => field.Origin.Name == "FromStorageId");
        Assert.Contains(fields, field => field.Origin.Name == "ToStorageId");
        Assert.All(fields, field => Assert.Contains(field.Origin, source.Metadata.GetProperties()));
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>Checks cold physical nullability and preserves the original codec.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Descriptor_OptionalTableSharingLiftsOnlyCarrierTypesAnd_KeepsDTOCodecAndSentinels(
        bool optional
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => ConfigureOptional(model, optional));
        using var cold = fixture.Create(MappingDefinitions.ConfigureBasic);
        var builder = new ModelBuilder(
            cold
                .GetService<IConventionSetBuilder>()
                .CreateConventionSet());

        ConfigureOptional(builder, optional);
        var detail = builder.Model.FindEntityType(typeof(OptionalDetail))!;
        var code = detail.FindProperty(nameof(OptionalDetail.Code))!;
        var table = StoreObjectIdentifier.Create(detail, StoreObjectType.Table)!.Value;
        var coldNullable = code.IsColumnNullable(table);

        // Act
        var definition = OfflineModelFixture.Descriptor<OptionalGraph>(context);
        var source = definition.Sources.Single();
        var fields = GraphWorksetDescriptor.AddressFields(definition, source);
        var codeField = fields.Single(field => field.Origin.Name == nameof(OptionalDetail.Code));
        var dto = fields.Single(field => field.Origin.Name == nameof(OptionalDetail.When));
        var relational = context
            .GetService<IDesignTimeModel>()
            .Model
            .GetRelationalModel()
            .FindTable("AddressShared", null)!;

        var stamp = new DateTimeOffset(638700000000000000L, TimeSpan.Zero);
        var codec = dto.Carrier.GetRelationalTypeMapping()
            .Converter!;

        // Assert
        Assert.False(code.IsNullable);
        Assert.Equal(optional, coldNullable);
        Assert.Equal(optional, relational.FindColumn(nameof(OptionalDetail.Code))!.IsNullable);
        Assert.Same(source.Metadata.FindProperty(nameof(OptionalDetail.Code)), codeField.Origin);
        Assert.Equal(
            optional
                ? typeof(int?)
                : typeof(int),
            codeField.Carrier.ClrType);

        Assert.Equal(optional, codeField.Carrier.IsNullable);
        Assert.Equal(-17, codeField.Carrier.Sentinel);
        Assert.Equal(
            optional
                ? typeof(DateTimeOffset?)
                : typeof(DateTimeOffset),
            dto.Carrier.ClrType);

        Assert.Equal(dto.Origin.Sentinel, dto.Carrier.Sentinel);
        Assert.Equal(stamp, codec.ConvertFromProvider(codec.ConvertToProvider(stamp)));
        Assert.Null(codec.ConvertFromProvider(null));
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>Preserves selected-leaf origins and physical NULL semantics.</summary>
    [Fact]
    public void Descriptor_TphLeafCarriers_KeepTheActualDeclaringPropertyAndLiftRequiredNativeNullableFields()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(ConfigureTph);

        // Act
        var definition = OfflineModelFixture.Descriptor<TphGraph>(context);
        var source = definition.Sources.Single();
        var fields = GraphWorksetDescriptor.AddressFields(definition, source);
        var code = fields.Single(field => field.Origin.Name == nameof(TphLeaf.Code));
        var locator = fields.Single(field => field.Carrier.Name == "L0");

        // Assert
        Assert.Equal(typeof(TphLeaf), source.Metadata.ClrType);
        Assert.Equal(typeof(TphBase), locator.Origin.DeclaringType.ClrType);
        Assert.False(code.Origin.IsNullable);
        Assert.True(code.Carrier.IsNullable);
        Assert.Equal(typeof(int?), code.Carrier.ClrType);
        Assert.Equal(-9, code.Carrier.Sentinel);
        Assert.DoesNotContain(fields, field => field.Origin == source.Metadata.FindDiscriminatorProperty());
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    internal static void ConfigureTph(
        ModelBuilder model
    )
    {
        model
            .Entity<TphBase>()
            .ToTable("AddressHierarchy")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<TphBase>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<TphBase>()
            .HasDiscriminator<string>("Kind")
            .HasValue<TphBase>("base")
            .HasValue<TphLeaf>("leaf");

        model
            .Entity<TphLeaf>()
            .Property(row => row.Code)
            .HasSentinel(-9);

        model.HasGraph<TphGraph>(graph =>
        {
            graph
                .IsDirected()
                .FixedInstance(1L);

            graph.HostNodes<TphLeaf>(node => node
                .HasNodeKey(row => row.Code)
                .WhereSource(row => row.Code > 0));
        });
    }

    /// <summary>Separates a virtual literal's primitive codec from a same-CLR physical locator codec.</summary>
    internal static void ConfigureLiteralCodec(
        ModelBuilder model
    )
    {
        model
            .Entity<LiteralCodecNode>()
            .ToTable("AddressLiteralCodecs")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<LiteralCodecNode>()
            .Property(row => row.StorageId)
            .ValueGeneratedNever()
            .HasConversion(
                value => (byte)(value + 1),
                value => (byte)(value - 1));

        var key = GraphKey.Components(
            (LiteralCodecKey value) => new
            {
                value.Kind,
                value.Id,
            },
            value => new LiteralCodecKey(value.Kind, value.Id));

        model.HasGraph<LiteralCodecGraph>(graph =>
        {
            graph
                .IsDirected()
                .FixedInstance(1L);

            graph.HostNodes<LiteralCodecNode>(node => node.HasNodeKey(
                key,
                row => new
                {
                    Kind = (byte)0,
                    row.Id,
                }));
        });
    }

    /// <summary>Rejects operational drift even without a layout marker or different CLR/store names.</summary>
    [Theory]
    [InlineData("codec")]
    [InlineData("alias")]
    [InlineData("nullable")]
    [InlineData("missing")]
    public void GraphAddressCarrierModel_LateCarrierOperationalDrift_IsRejectedBeforePublication(
        string variant
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(
            model =>
            {
                if (variant is "nullable")
                {
                    ConfigureOptional(model, optional: true);
                }
                else
                {
                    ConfigureScalar(model);
                }
            },
            conventions: conventions => conventions.Conventions.Add(_ => new MappingFinalizingProbe(model =>
            {
                var origin = model.FindEntityType(
                    variant is "nullable"
                        ? typeof(OptionalDetail)
                        : typeof(AddressEdge))!;

                var identity = (variant is "nullable"
                    ? typeof(OptionalGraph)
                    : typeof(AddressGraph)).FullName!;

                var carrier = model.FindEntityType(
                    GraphWorksetDescriptor.Name(identity)
                    + ":Address:"
                    + GraphWorksetDescriptor.Name(origin.Name))!;

                if (variant is "codec")
                {
                    var property = carrier.FindProperty("L0")!;
                    var mapping = ((IProperty)property).GetRelationalTypeMapping();
                    ((IMutableProperty)property).SetTypeMapping(
                        mapping.WithComposedConverter(
                            new ValueConverter<long, long>(value => value + 1, value => value - 1)));
                }
                else if (variant is "alias")
                {
                    carrier.FindProperty("P0")!.SetColumnName("P2");
                }
                else if (variant is "nullable")
                {
                    carrier.FindProperty("P0")!.SetIsNullable(false);
                }
                else
                {
                    carrier.RemoveProperty(carrier.FindProperty("P0")!);
                }
            })));

        // Act
        // WHY: Record.Exception invokes this callback synchronously before the captured resource is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var error = Record.Exception(() => context.Model);

        // Assert
        var failure = Assert.IsType<GraphMappingException>(error);
        Assert.Equal(
            variant is "codec"
                ? GraphMappingFailureReason.InvalidManifest
                : GraphMappingFailureReason.ModelChangedAfterQualification,
            failure.Reason);

        Assert.Contains(
            variant is "codec"
                ? "address carrier"
                : "later convention",
            failure.Message,
            StringComparison.OrdinalIgnoreCase);

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>Retains genuine legacy PK-only metadata while refusing absent new raw fields.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Descriptor_LegacyPKOnlyRows_KeepBindingAndRequireCompleteOriginsOnlyForRawUse(
        bool completePk
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(
            model => ConfigureLegacy(model, completePk),
            conventions: ConfigureLegacyConventions);

        // Act
        var definition = OfflineModelFixture.Descriptor<AddressGraph>(context);
        var source = definition.Sources.Single(candidate => candidate.Kind is GraphSourceKind.Edge);
        var manifest = (string)context.Model.FindAnnotation(GraphManifest.AnnotationName)!.Value!;
        var carrier = context.Model.FindEntityType(definition.Workset.AddressEntityName(source.Metadata.Name))!;
        var failure = Record.Exception(() => GraphWorksetDescriptor.AddressFields(definition, source));
        using var document = JsonDocument.Parse(manifest);

        // Assert
        Assert.Equal(
            GraphManifest.Version,
            document
                .RootElement[0]
                .GetInt32());

        Assert.Null(context.Model.FindEntityType(definition.Workset.AddressEntityName(typeof(AddressNode).FullName!)));
        Assert.DoesNotContain(
            carrier.GetProperties(),
            property =>
                property.Name.StartsWith('P'));

        Assert.Equal(37L, source.Metadata.FindProperty(nameof(AddressEdge.StorageId))!.Sentinel);
        Assert.Null(carrier.FindProperty("L0")!.Sentinel);

        if (completePk)
        {
            Assert.Null(failure);
        }
        else
        {
            Assert.Equal(
                GraphMappingFailureReason.InvalidManifest,
                Assert.IsType<GraphMappingException>(failure)
                    .Reason);
        }

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>Builds either a narrow legacy locator or a complete PK-only origin tuple.</summary>
    internal static void ConfigureLegacy(
        ModelBuilder model,
        bool completePk
    )
    {
        ConfigureScalar(model);

        if (completePk)
        {
            model
                .Entity<AddressEdge>()
                .HasKey(row => new
                {
                    row.StorageId,
                    row.From,
                    row.Id,
                    row.To,
                });
        }
    }

    /// <summary>Captures the genuine legacy query shape before normal qualification and publication.</summary>
    internal static void ConfigureLegacyConventions(
        ModelConfigurationBuilder conventions
    )
    {
        // WHY: A legacy model predates the new derived fields. Removing them after capture
        // would correctly test later-convention drift rather than legacy binding compatibility.
        conventions.Conventions.Remove<GraphModelCaptureConvention>();
        conventions.Conventions.Add(_ => new MappingFinalizingProbe(RemoveNewAddressMetadata));
        conventions.Conventions.Add(services => new GraphModelCaptureConvention(
            services.GetRequiredService<IEnumerable<IGraphProviderModelPolicy>>(),
            services.GetRequiredService<ITypeMappingSource>()));
    }

    /// <summary>Retains a genuine legacy Edge shape without unrelated new Address rows or fields.</summary>
    private static void RemoveNewAddressMetadata(
        IConventionModel model
    )
    {
        var prefix = GraphWorksetDescriptor.Name(typeof(AddressGraph).FullName!) + ":Address:";
        var nodeName = prefix + GraphWorksetDescriptor.Name(typeof(AddressNode).FullName!);
        var edge = model.FindEntityType(prefix + GraphWorksetDescriptor.Name(typeof(AddressEdge).FullName!))!;
        model.RemoveEntityType(model.FindEntityType(nodeName)!);

        foreach (var property in edge
            .GetProperties()
            .Where(property =>
                property.Name.StartsWith('P'))
            .ToArray())
        {
            edge.RemoveProperty(property);
        }

        var previous = edge.FindProperty("L0")!;
        var mapping = ((IProperty)previous).GetRelationalTypeMapping();
        edge.RemoveProperty(previous);
        var legacy = edge.AddIndexerProperty("L0", previous.ClrType)!;
        legacy.SetIsNullable(false);
        legacy.SetValueGenerated(ValueGenerated.Never);
        legacy.SetColumnType(mapping.StoreType);
        ((IMutableProperty)legacy).SetTypeMapping(mapping);
    }

    /// <summary>Builds a real optional shared-table dependent without altering its Host property types.</summary>
    internal static void ConfigureOptional(
        ModelBuilder model,
        bool optional
    )
    {
        model
            .HasCharSet("utf8mb4")
            .UseCollation("utf8mb4_unicode_ci");

        model
            .Entity<OptionalOwner>()
            .ToTable("AddressShared")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<OptionalDetail>()
            .ToTable("AddressShared")
            .HasKey(row => row.Id);

        model
            .Entity<OptionalOwner>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<OptionalDetail>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<OptionalOwner>()
            .HasOne(row => row.Detail)
            .WithOne()
            .HasForeignKey<OptionalDetail>(row => row.Id);

        model
            .Entity<OptionalOwner>()
            .Navigation(row => row.Detail)
            .IsRequired(!optional);

        model
            .Entity<OptionalDetail>()
            .Property(row => row.Code)
            .HasSentinel(-17);

        model
            .Entity<OptionalDetail>()
            .Property(row => row.When)
            .HasConversion(
                value => value.UtcTicks,
                value => new DateTimeOffset(value, TimeSpan.Zero))
            .HasColumnType("bigint")
            .HasSentinel(new DateTimeOffset(638600000000000000L, TimeSpan.Zero));

        model.HasGraph<OptionalGraph>(graph =>
        {
            graph
                .IsDirected()
                .FixedInstance(1L);

            graph.HostNodes<OptionalDetail>(node => node
                .HasNodeKey(row => row.Code)
                .HasVersion(row => row.When)
                .HasIncarnation(row => row.Token)
                .WhereSource(row => row.Code > 0));
        });
    }

    /// <summary>Declares separate physical and logical identities with model-only Host payload.</summary>
    internal static void ConfigureScalar(
        ModelBuilder model
    )
    {
        model
            .Entity<AddressNode>()
            .ToTable("AddressNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<AddressNode>()
            .Property(row => row.StorageId)
            .ValueGeneratedNever();

        model
            .Entity<AddressEdge>()
            .ToTable("AddressEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<AddressEdge>()
            .Property(row => row.StorageId)
            .ValueGeneratedNever()
            .HasSentinel(37L);

        model.HasGraph<AddressGraph>(graph =>
        {
            graph
                .IsDirected()
                .IsMultigraph()
                .FixedInstance(1L);

            graph.HostNodes<AddressNode>(node => node.HasNodeKey(row => row.Id));
            graph.Edges<AddressEdge>(edge => edge
                .HasEdgeKey(row => row.Id)
                .HasSource(row => row.From)
                .HasTarget(row => row.To));
        });
    }

    /// <summary>Selects a separate physical locator and logical node/edge identity.</summary>
    public sealed class AddressGraph : GraphAccess<long, long, long> { }

    /// <summary>Provides graph identity and unrelated Host payload.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class AddressNode
    {
        /// <summary>Gets or sets the actual physical locator.</summary>
        public long StorageId { get; set; }

        /// <summary>Gets or sets the logical node identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets unrelated model-only data.</summary>
        public string? Payload { get; set; }
    }

    /// <summary>Provides named edge identity and direct endpoints.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class AddressEdge
    {
        /// <summary>Gets or sets the actual physical locator.</summary>
        public long StorageId { get; set; }

        /// <summary>Gets or sets the named edge identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the source identity.</summary>
        public long From { get; set; }

        /// <summary>Gets or sets the target identity.</summary>
        public long To { get; set; }
    }

    /// <summary>Selects model-valued proof fields on an optional shared dependent.</summary>
    public sealed class OptionalGraph : GraphAccess<long, int> { }

    /// <summary>Owns the physical table independently of dependent participation.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class OptionalOwner
    {
        /// <summary>Gets or sets the shared physical identity.</summary>
        public int Id { get; set; }

        /// <summary>Gets or sets the optional dependent.</summary>
        public OptionalDetail? Detail { get; set; }
    }

    /// <summary>Preserves required model properties whose native shared columns can be nullable.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class OptionalDetail
    {
        /// <summary>Gets or sets the shared physical identity.</summary>
        public int Id { get; set; }

        /// <summary>Gets or sets a required model key.</summary>
        public int Code { get; set; }

        /// <summary>Gets or sets an explicitly converted model proof stamp.</summary>
        public DateTimeOffset When { get; set; }

        /// <summary>Gets or sets the model incarnation.</summary>
        public Guid Token { get; set; }

        /// <summary>Gets or sets unrelated model-only payload.</summary>
        public string? Payload { get; set; }
    }

    /// <summary>Selects one actual TPH leaf.</summary>
    public sealed class TphGraph : GraphAccess<long, int> { }

    /// <summary>Defines the shared physical TPH locator.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public class TphBase
    {
        /// <summary>Gets or sets the actual physical identity.</summary>
        public int Id { get; set; }
    }

    /// <summary>Defines a required model field stored in a physically nullable shared column.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class TphLeaf : TphBase
    {
        /// <summary>Gets or sets the leaf's logical identity.</summary>
        public int Code { get; set; }
    }

    /// <summary>Preserves a virtual kind independently of the mapped logical identity.</summary>
    /// <param name="Kind">The canonical resource kind.</param>
    /// <param name="Id">The actual logical identity.</param>
    public readonly record struct LiteralCodecKey(
        byte Kind,
        Guid Id
    );

    /// <summary>Selects the virtual component transport.</summary>
    public sealed class LiteralCodecGraph : GraphAccess<long, LiteralCodecKey> { }

    /// <summary>Defines a same-CLR physical locator with a different actual native codec.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class LiteralCodecNode
    {
        /// <summary>Gets or sets the converted physical identity.</summary>
        public byte StorageId { get; set; }

        /// <summary>Gets or sets the unconverted logical identity.</summary>
        public Guid Id { get; set; }
    }
}
