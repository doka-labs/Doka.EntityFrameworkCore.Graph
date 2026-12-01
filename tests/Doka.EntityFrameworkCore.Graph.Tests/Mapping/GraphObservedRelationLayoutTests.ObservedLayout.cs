namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphObservedRelationLayoutTests
{
    /// <summary>Promotes alternate incoming fields and keeps direct and joined purposes distinct.</summary>
    [Fact]
    public void ObservedLayout_IncomingAlternateKeys_UseTheActualPrincipalCarrierAndPreservePurposeOccurrences()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(ConfigureLookup);
        var definition = OfflineModelFixture.Descriptor<LookupGraph>(context);
        var dependent = definition.Sources.Single(source => source.Kind is GraphSourceKind.Edge);

        // Act
        var joined = GraphWorksetDescriptor.ObservedLayout(definition, dependent, dependent.SourceKey!);
        var direct = GraphWorksetDescriptor.ObservedLayout(definition, dependent, dependent.TargetKey!);
        var foreignText = GraphWorksetDescriptor
            .AddressFields(definition, dependent)
            .Single(field => field.Origin.Name == nameof(LookupEdge.FromA));

        // Assert
        Assert.Equal(24, foreignText.Origin.GetMaxLength());
        Assert.Equal(foreignText.Origin.GetMaxLength(), foreignText.Carrier.GetMaxLength());
        Assert.Equal(GraphEndpointBindingKind.PrincipalJoin, joined.Endpoint.BindingKind);
        Assert.Equal(GraphEndpointBindingKind.Direct, direct.Endpoint.BindingKind);
        Assert.Same(dependent, joined.DependentSource);
        Assert.Same(dependent.SourceKey, joined.Endpoint);
        Assert.Same(dependent.TargetKey, direct.Endpoint);
        Assert.Same(joined.Source, direct.Source);
        Assert.NotSame(joined.Endpoint, direct.Endpoint);
        Assert.Equal(s_namesStorageIdAltAAltBId, joined.Fields.Select(field => field.Origin.Name));
        Assert.Equal(s_namesL0P0P1P2, joined.Fields.Select(field => field.Carrier.Name));
        Assert.Same(
            context.Model.FindEntityType(definition.Workset.NodeEntityName)!.FindProperty("OperationId"),
            joined.OperationId);

        Assert.Same(
            context.Model.FindEntityType(definition.Workset.NodeEntityName)!.FindProperty("Sequence"),
            joined.Sequence);

        Assert.Equal(typeof(Guid), joined.OperationId.ClrType);
        Assert.Equal(typeof(long), joined.Sequence.ClrType);
        Assert.Equal(s_namesStorageId, Origins(joined, joined.PrimaryKey));
        Assert.Equal(s_namesAltBAltA, Origins(joined, joined.PrincipalKey));
        Assert.Equal(s_namesId, Origins(direct, direct.PrincipalKey));
        Assert.Equal(s_namesId, Origins(joined, joined.CanonicalKey));
        Assert.Equal(joined.CanonicalKey, direct.CanonicalKey);
        Assert.Equal((byte)7, joined.Source.Key!.Components[0].Literal!.Value);
        Assert.Equal(1, joined.Source.Key.Components[1].Index);
        Assert.Equal(typeof(LookupBase), joined.Fields[0].Origin.DeclaringType.ClrType);
        Assert.Equal(typeof(LookupBase), joined.Fields[1].Origin.DeclaringType.ClrType);
        Assert.Equal(
            24,
            joined
                .Fields[1]
                .Carrier
                .GetMaxLength());

        Assert.True(
            joined
                .Fields[1]
                .Carrier
                .IsFixedLength());

        Assert.False(
            joined
                .Fields[1]
                .Carrier
                .IsUnicode());

        Assert.Equal(
            joined
                .Fields[1]
                .Origin
                .GetRelationalTypeMapping()
                .StoreType,
            joined
                .Fields[1]
                .Carrier
                .GetRelationalTypeMapping()
                .StoreType);

        Assert.DoesNotContain(joined.Fields, field => field.Origin.Name == nameof(LookupNode.Payload));
        Assert.All(
            joined.Fields,
            field => Assert.Same(
                joined.Source.Metadata.FindProperty(field.Origin.Name),
                field.Origin));

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>Different source properties retain every use even when native storage shares one column.</summary>
    [Fact]
    public void ObservedLayout_IncomingPhysicalAliases_KeepDistinctPropertyUsesAndLookupOrdinals()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(ConfigureAliases);
        var definition = OfflineModelFixture.Descriptor<AliasGraph>(context);
        var dependent = definition.Sources.Single(source => source.Kind is GraphSourceKind.Edge);

        // Act
        var from = GraphWorksetDescriptor.ObservedLayout(definition, dependent, dependent.SourceKey!);
        var to = GraphWorksetDescriptor.ObservedLayout(definition, dependent, dependent.TargetKey!);
        var first = from.Fields[from.PrincipalKey[0]];
        var second = to.Fields[to.PrincipalKey[0]];

        // Assert
        Assert.Equal(nameof(AliasOwner.Alt), first.Origin.Name);
        Assert.Equal(nameof(AliasNode.Alt), second.Origin.Name);
        Assert.NotSame(from.Source, to.Source);
        Assert.NotSame(from.Source.Metadata, to.Source.Metadata);
        Assert.NotSame(first.Origin, second.Origin);
        Assert.NotSame(first.Carrier, second.Carrier);
        Assert.Equal(from.Source.Metadata.GetTableName(), to.Source.Metadata.GetTableName());
        Assert.Equal(first.Origin.GetColumnName(), second.Origin.GetColumnName());
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>Incoming copied fields share the existing physical NULL, facet and codec authority.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ObservedLayout_IncomingSharedTableKey_KeepsItsNativeNullableCodecAndSentinel(
        bool optional
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => ConfigureShared(model, optional));
        var definition = OfflineModelFixture.Descriptor<SharedGraph>(context);
        var dependent = definition.Sources.Single(source => source.Kind is GraphSourceKind.Edge);
        var stamp = new DateTimeOffset(638700000000000000L, TimeSpan.Zero);

        // Act
        var layout = GraphWorksetDescriptor.ObservedLayout(definition, dependent, dependent.SourceKey!);
        var field = layout.Fields[Assert.Single(layout.PrincipalKey)];
        var codec = field.Carrier.GetRelationalTypeMapping()
            .Converter!;

        // Assert
        Assert.Equal(nameof(SharedNode.When), field.Origin.Name);
        Assert.False(field.Origin.IsNullable);
        Assert.Equal(optional, field.Carrier.IsNullable);
        Assert.Equal(
            optional
                ? typeof(DateTimeOffset?)
                : typeof(DateTimeOffset),
            field.Carrier.ClrType);

        Assert.Equal(field.Origin.Sentinel, field.Carrier.Sentinel);
        Assert.Equal(
            "bigint",
            field.Carrier.GetRelationalTypeMapping()
                .StoreType);

        Assert.Equal(stamp, codec.ConvertFromProvider(codec.ConvertToProvider(stamp)));
        Assert.Null(codec.ConvertFromProvider(null));
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>Equivalent names, property references and entity types cannot replace an actual occurrence.</summary>
    [Theory]
    [InlineData("source")]
    [InlineData("endpoint")]
    [InlineData("foreign-model")]
    public void ObservedLayout_ObservedLayout_RejectsClonedOrForeignSourceAndEndpointMetadata(
        string variant
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(ConfigureLookup);
        var definition = OfflineModelFixture.Descriptor<LookupGraph>(context);
        var dependent = definition.Sources.Single(source => source.Kind is GraphSourceKind.Edge);
        var source = variant switch
        {
            "source" => dependent.Rebind(context.Model),
            "foreign-model" => dependent.Rebind(
                context.GetService<IDesignTimeModel>()
                    .Model),
            _ => dependent,
        };

        var endpoint = variant is "endpoint"
            ? dependent.SourceKey!.Rebind(context.Model)
            : dependent.SourceKey!;

        // Act
        var failure = Record.Exception(() => GraphWorksetDescriptor.ObservedLayout(definition, source, endpoint));

        // Assert
        Assert.Equal(
            GraphMappingFailureReason.InvalidManifest,
            Assert.IsType<GraphMappingException>(failure)
                .Reason);

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }
}
