namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphLiteralKeyComponentTests
{
    /// <summary>
    /// Observes the existing coordinate before carrier selection resolves its actual provider mapping.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Reconcile_ExistingQueryLiteral_CoordinateReusesItsActualMappingBeforeEfPublishesTheCache(
        bool shadow
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(MappingDefinitions.ConfigureBasic);
        var model = new ModelBuilder(
            context
                .GetService<IConventionSetBuilder>()
                .CreateConventionSet());

        Configure(model, shadow: shadow);
        var convention = (IConventionModel)model.Model;
        var policies = context
            .GetService<IEnumerable<IGraphProviderModelPolicy>>()
            .ToArray();

        var mappings = context.GetService<ITypeMappingSource>();
        var definitions = GraphModelCompiler.Bind(convention, GraphDeclarationStore.Get(model.Model));

        // WHY: Reconcile creates these rows before selecting carriers. Observe that exact
        // boundary; an appended finalizing probe runs after property-aware lookup can publish its cache.
        GraphWorksetModelConvention.Apply(convention, definitions, mappings);
        var node = convention.FindEntityType(
            GraphWorksetDescriptor.Name(
                definitions.Single()
                    .Identity)
            + ":Node")!;

        var property = node.FindProperty("K0")!;
        var hadPublishedMapping = property.FindTypeMapping() is not null;

        // Act
        GraphModelCompiler.Reconcile(convention, policies, mappings);
        var descriptor = GraphModelCompiler
            .Capture(convention, policies, mappings)
            .Single();

        var mapping = (RelationalTypeMapping)mappings.FindMapping((IProperty)property)!;
        var literal = descriptor.Sources.Single(source => source.Metadata.ClrType == typeof(LiteralUser))
            .Key!.Components[0].NativeValue!;

        // Assert
        Assert.False(hadPublishedMapping);
        Assert.Equal(literal.ColumnType, mapping.StoreType);
        Assert.Equal(literal.ProviderClrType, mapping.Converter?.ProviderClrType ?? mapping.ClrType);
        Assert.Null(mapping.Converter);
        Assert.Null(literal.Converter);
        Assert.Empty(descriptor.Workset.LiteralCarriers);
        Assert.Null(descriptor.StorageShape);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }
}
