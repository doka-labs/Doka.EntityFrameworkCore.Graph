namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphAddressCarrierModelTests
{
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
}
