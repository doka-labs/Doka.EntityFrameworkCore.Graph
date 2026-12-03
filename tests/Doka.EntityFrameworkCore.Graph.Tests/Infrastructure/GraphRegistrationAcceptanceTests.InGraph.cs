namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphRegistrationAcceptanceTests
{
    [Fact]
    public void InGraph_ContextsSharingModelAndProvider_KeepTheirOwnDefaultsAndHardLimits()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var first = fixture.Create(
            MappingDefinitions.ConfigureBasic,
            graphOptions: graph => graph
                .QueryDefaults(
                    new GraphQueryOptions
                    {
                        MaxExaminedTransitions = 90,
                        MaxRetainedSearchStates = 20,
                    })
                .QueryLimits(new GraphQueryOptions { MaxExaminedTransitions = 70 }));

        // WHY: EF keeps models in a size-limited memory cache that the contexts of this process share and skips
        // storing a model when it is full, so the shared model is passed explicitly instead of through that cache.
        using var second = fixture.Create(
            MappingDefinitions.ConfigureBasic,
            model: first.Model,
            graphOptions: graph => graph
                .QueryDefaults(
                    new GraphQueryOptions
                    {
                        MaxExaminedTransitions = 8,
                        MaxRetainedSearchStates = 2,
                    })
                .QueryLimits(new GraphQueryOptions { MaxExaminedTransitions = 7 }));

        // Act
        var firstBinding = first
            .Graph<BasicGraph>()
            .InGraph(Guid.Empty)
            .Binding;

        var secondBinding = second
            .Graph<BasicGraph>()
            .InGraph(Guid.Empty)
            .Binding;

        // Assert
        Assert.Same(first.Model, second.Model);
        Assert.Same(first.GetService<IModelSource>(), second.GetService<IModelSource>());
        Assert.Equal(70, firstBinding.QueryOptions.MaxExaminedTransitions);
        Assert.Equal(20, firstBinding.QueryOptions.MaxRetainedSearchStates);
        Assert.Equal(7, secondBinding.QueryOptions.MaxExaminedTransitions);
        Assert.Equal(2, secondBinding.QueryOptions.MaxRetainedSearchStates);
        Assert.NotSame(firstBinding.Context, secondBinding.Context);
    }
}
