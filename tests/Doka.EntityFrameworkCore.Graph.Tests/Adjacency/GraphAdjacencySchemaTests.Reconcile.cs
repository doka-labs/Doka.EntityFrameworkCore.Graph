namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphAdjacencySchemaTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Reconcile_Reconciliation_RetiresOnlyUnchangedTablesAndKeepsHostAdoptedRelationships(
        bool adopted
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(MappingDefinitions.ConfigureBasic);
        var model = new ModelBuilder(
            context
                .GetService<IConventionSetBuilder>()
                .CreateConventionSet());

        MappingDefinitions.ConfigureBasic(model);
        model.HasGraph<BasicGraph>(graph => graph.Adjacency(storage => storage.ToTables("OwnedAdj")));
        var policies = context
            .GetService<IEnumerable<IGraphProviderModelPolicy>>()
            .ToArray();

        var convention = (IConventionModel)model.Model;
        GraphModelCompiler.Reconcile(convention, policies, context.GetService<ITypeMappingSource>());
        GraphModelCompiler.Reconcile(convention, policies, context.GetService<ITypeMappingSource>());
        var headerName = GraphAdjacencyModelConvention.EntityName("basic", GraphAdjacencyTableRole.Scope);
        var header = convention.FindEntityType(headerName)!;
        var relationships = header
            .GetForeignKeys()
            .ToArray();

        if (adopted)
        {
            model
                .SharedTypeEntity<Dictionary<string, object>>(headerName)
                .Property<string>("HostCaption");
        }

        var declaration = GraphDeclarationStore
            .Get(model.Model)
            .Single()
            .Clone();

        declaration.Adjacency = null;
        GraphDeclarationStore.Set(model.Model, declaration);

        // Act
        GraphModelCompiler.Reconcile(convention, policies, context.GetService<ITypeMappingSource>());
        var retained = convention.FindEntityType(headerName);
        var remaining = convention
            .GetEntityTypes()
            .Where(entity =>
                entity
                    .GetTableName()
                    ?.StartsWith("OwnedAdj", StringComparison.Ordinal)
                == true)
            .ToArray();

        // Assert
        Assert.Equal(adopted, retained is not null);

        if (adopted)
        {
            Assert.Same(header, retained);
            Assert.NotNull(retained!.FindProperty("HostCaption"));
            Assert.All(relationships, relationship => Assert.True(relationship.IsInModel));
            Assert.Null(retained.FindAnnotation(GraphAdjacencyDescriptor.AnnotationName));
        }
        else
        {
            Assert.Empty(remaining);
        }

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }
}
