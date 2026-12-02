namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNodeLifecycleTests
{
    /// <summary>Preserves a filtered compact source's physical shape between planning and final capture.</summary>
    [Fact]
    public void GetService_FilteredCompactNodeShape_SurvivesIndexPlanningAndFinalModelCapture()
    {
        // Arrange
        var options = new DbContextOptionsBuilder<NativeContext>()
            .UseMySql(
                "Server=127.0.0.1;Database=offline_lifecycle;User ID=offline",
                MySqlServerVersion.MariaDb(new Version(12, 3, 3)),
                provider => provider.UseGraphs())
            .ReplaceService<IModelCacheKeyFactory, NativeModelCacheKeyFactory>()
            .Options;

        using var context = new NativeContext(options) { Configuration = model => Configure(model, false, true) };

        // Act
        var runtime = context.Model;
        var design = context.GetService<IDesignTimeModel>()
            .Model;

        var actual = GraphModelMapping.Get(runtime, typeof(LifecycleGraph));
        var declared = GraphModelMapping.Get(design, typeof(LifecycleGraph));

        // Assert
        Assert.NotNull(actual.Adjacency);
        Assert.Equal(declared.StorageShape, actual.StorageShape);
        Assert.NotEmpty(actual.Adjacency!.Tables);
        Assert.Contains(actual.Adjacency.Tables, table => table.Role is GraphAdjacencyTableRole.CompactNode);
        Assert.Equal(
            ConnectionState.Closed,
            context.Database.GetDbConnection()
                .State);
    }
}
