namespace Doka.EntityFrameworkCore.Graph.Tests;

/// <summary>Inserts the PostgreSQL timestamp transport convention once before the graph capture boundary.</summary>
public sealed class PostgresGraphWorksetModelPolicyTests
{
    /// <summary>Reapplying the plugin keeps one timestamp convention ahead of the single capture boundary.</summary>
    [Fact]
    public void ModifyConventions_RepeatedPlugin_KeepsOneTimestampConventionBeforeCapture()
    {
        // Arrange
        using var context = new MappingContext(
            new DbContextOptionsBuilder<MappingContext>()
                .UseNpgsql("Host=127.0.0.1;Database=GraphAcceptance", provider => provider.UseGraphs())
                .ReplaceService<IModelCacheKeyFactory, MappingModelCacheKeyFactory>()
                .Options)
        {
            Configuration = MappingDefinitions.ConfigureBasic,
        };

        var conventions = context
            .GetService<IConventionSetBuilder>()
            .CreateConventionSet();

        var plugin = context
            .GetService<IEnumerable<IConventionSetPlugin>>()
            .OfType<PostgresGraphWorksetModelPolicy>()
            .Single();

        // Act
        var first = ((IConventionSetPlugin)plugin).ModifyConventions(conventions);
        var second = ((IConventionSetPlugin)plugin).ModifyConventions(conventions);
        var timestamp =
            conventions.ModelFinalizingConventions.FindIndex(convention
                => convention is PostgresGraphTimestampModelConvention);

        var capture =
            conventions.ModelFinalizingConventions.FindIndex(convention => convention is GraphModelCaptureConvention);

        // Assert
        Assert.Same(conventions, first);
        Assert.Same(conventions, second);
        Assert.Single(
            conventions.ModelFinalizingConventions,
            convention => convention is PostgresGraphTimestampModelConvention);

        Assert.Single(conventions.ModelFinalizingConventions, convention => convention is GraphModelCaptureConvention);
        Assert.True(timestamp < capture);
    }
}
