namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphAdjacencySchemaTests
{
    [Fact]
    public void SharedTypeEntity_ExplicitHostRegistration_RevokesOwnershipEvenWithoutASchemaChange()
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

        var properties = owned
            .Entity
            .GetProperties()
            .Select(property => property.Name)
            .ToArray();

        var relationships = owned
            .Entity
            .GetForeignKeys()
            .ToArray();

        // Act
        model.SharedTypeEntity<Dictionary<string, object>>(owned.Entity.Name);
        var unchanged = owned.IsUnchanged;

        // Assert
        Assert.Equal(ConfigurationSource.Explicit, owned.Entity.GetConfigurationSource());
        Assert.False(unchanged);
        Assert.Equal(
            properties,
            owned
                .Entity
                .GetProperties()
                .Select(property => property.Name));

        Assert.Equal(relationships, owned.Entity.GetForeignKeys());
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }
}
