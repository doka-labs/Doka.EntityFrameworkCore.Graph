namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphAdjacencySchemaTests
{
    [Fact]
    public void GraphAdjacencySchema_GraphRequiredFkPromotion_RemainsOwnedAfterItsCompleteSchemaIsSealed()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(MappingDefinitions.ConfigureBasic);
        var model = new ModelBuilder(
            context
                .GetService<IConventionSetBuilder>()
                .CreateConventionSet());

        MappingDefinitions.ConfigureBasic(model);
        model.HasGraph<BasicGraph>(graph => graph.Adjacency(storage => storage.ToTables("OwnedSource")));
        var convention = (IConventionModel)model.Model;
        GraphModelCompiler.Reconcile(
            convention,
            context
                .GetService<IEnumerable<IGraphProviderModelPolicy>>()
                .ToArray(),
            context.GetService<ITypeMappingSource>());

        var owned = GraphIndexOwnership
            .For(convention)
            .AdjacencyEntities
            .Single(item =>
                item.Role is GraphAdjacencyTableRole.Scope);

        // Act
        var unchanged = owned.IsUnchanged;

        // Assert
        Assert.Equal(ConfigurationSource.DataAnnotation, owned.Entity.GetConfigurationSource());
        Assert.True(owned.HasSnapshot);
        Assert.True(unchanged);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }
}
