namespace Doka.EntityFrameworkCore.Graph.Benchmarks.Tests;

/// <summary>Checks the real provider/runtime setup policy without opening a native connection.</summary>
public sealed class BenchmarkTimeoutTests
{
    /// <summary>Zero remains unlimited and an explicit positive policy reaches actual generated commands.</summary>
    /// <param name="engine">The configured native provider family.</param>
    /// <param name="seconds">The explicitly chosen ordinary-command policy.</param>
    [Theory]
    [InlineData("mariadb123", 0)]
    [InlineData("mariadb123", 37)]
    [InlineData("postgres18", 0)]
    [InlineData("postgres18", 37)]
    [InlineData("sqlite-memory", 0)]
    [InlineData("sqlite-memory", 37)]
    public void ApplyCommandTimeout_ExplicitPolicy_ReachesEfAndNativeCommands(
        string engine,
        int seconds
    )
    {
        // Arrange
        using var sqlite = new SqliteConnection("Data Source=:memory:");
        var connection = engine.StartsWith("postgres", StringComparison.Ordinal)
            ? "Host=127.0.0.1;Database=benchmark;Username=benchmark;Pooling=false"
            : "Server=127.0.0.1;Database=benchmark;User ID=benchmark;Pooling=false";

        var options = new DbContextOptionsBuilder<GraphBenchmarkContext>();
        GraphBenchmarkDatabase.ConfigureOptions(options, engine, connection, sqlite, seconds);
        using var context = new GraphBenchmarkContext(
            options.Options,
            static model => model
                .Entity<TimeoutProbe>()
                .HasKey(row => row.Id));

        // Act
        GraphBenchmarkDatabase.ApplyCommandTimeout(context, seconds);
        using var command = context
            .Set<TimeoutProbe>()
            .Where(row => row.Id == 1)
            .CreateDbCommand();

        // Assert
        Assert.Equal(seconds, context.Database.GetCommandTimeout());
        Assert.Equal(seconds, command.CommandTimeout);
        Assert.Equal(
            ConnectionState.Closed,
            context.Database.GetDbConnection()
                .State);
    }

    /// <summary>A malformed negative policy is rejected before a provider or connection is acquired.</summary>
    [Fact]
    public void ConfigureOptions_NegativePolicy_IsRejectedBeforeProviderConfiguration()
    {
        // Arrange
        var options = new DbContextOptionsBuilder<GraphBenchmarkContext>();

        // Act
        var error = Record.Exception(() => GraphBenchmarkDatabase.ConfigureOptions(
            options,
            "mariadb123",
            string.Empty,
            null,
            -1));

        // Assert
        Assert.IsType<ArgumentOutOfRangeException>(error);
        Assert.False(options.IsConfigured);
    }

    /// <summary>Defines the smallest real mapped query needed to inspect its native command.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class TimeoutProbe
    {
        /// <summary>Gets or sets the mapped native query key.</summary>
        public int Id { get; set; }
    }
}
