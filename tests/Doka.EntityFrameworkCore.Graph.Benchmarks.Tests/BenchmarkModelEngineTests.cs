using Doka.Graph.Testing;

namespace Doka.EntityFrameworkCore.Graph.Benchmarks.Tests;

/// <summary>Finalizes the actual large-workload mapping without acquiring a native server.</summary>
public sealed class BenchmarkModelEngineTests
{
    /// <summary>MySQL principals explicitly qualify InnoDB; other providers receive no MySQL annotation.</summary>
    /// <param name="engine">The actual configured provider family.</param>
    /// <param name="adjacency">Whether native original/endpoint witnesses are requested.</param>
    [Theory]
    [InlineData("mariadb123", true)]
    [InlineData("mariadb123", false)]
    [InlineData("postgres18", true)]
    [InlineData("sqlite-memory", true)]
    public void ActualWorkloadFinalizesWithProviderScopedEngineQualification(
        string engine,
        bool adjacency
    )
    {
        // Arrange
        using var sqlite = new SqliteConnection("Data Source=:memory:");
        var connection = engine.StartsWith("postgres", StringComparison.Ordinal)
            ? "Host=127.0.0.1;Database=benchmark;Username=benchmark;Pooling=false"
            : "Server=127.0.0.1;Database=benchmark;User ID=benchmark;Pooling=false";

        var options = new DbContextOptionsBuilder<GraphBenchmarkContext>();
        GraphBenchmarkDatabase.ConfigureOptions(options, engine, connection, sqlite, 0);
        options.ReplaceService<IModelCacheKeyFactory, GraphBenchmarkModelCacheKey>();
        using var context = new GraphBenchmarkContext(
            options.Options,
            model => GraphScalabilityWorkload.Configure(model, adjacency));

        // Act
        var model = context.GetService<IDesignTimeModel>()
            .Model;

        // Assert
        // WHY: Graph adds keyless query worksets during finalization. This fixture owns the
        // three authoritative principal tables, rather than those later virtual query shapes.
        Type[] principals =
        [
            typeof(GraphScaleInstance),
            typeof(GraphScaleNode),
            typeof(GraphScaleEdge),
        ];

        Assert.All(
            principals,
            type =>
            {
                var entity = model.FindEntityType(type);
                Assert.NotNull(entity);
                Assert.Equal(
                    engine == "mariadb123"
                        ? "InnoDB"
                        : null,
                    entity.FindAnnotation("Doka:MySql:StorageEngine")
                        ?.Value);
            });

        Assert.Equal(
            ConnectionState.Closed,
            context.Database.GetDbConnection()
                .State);
    }
}
