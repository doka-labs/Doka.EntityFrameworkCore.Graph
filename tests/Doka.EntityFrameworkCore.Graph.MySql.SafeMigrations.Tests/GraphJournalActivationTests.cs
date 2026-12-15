namespace Doka.EntityFrameworkCore.Graph.MySql.SafeMigrations.Tests;

/// <summary>Checks that the migration differ follows the context even when service roots are shared.</summary>
public sealed class GraphJournalActivationTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void GetDifferences_SharedSafeServices_SelectsOnlyConfiguredContexts(
        bool safeFirst
    )
    {
        // Arrange
        using var services = CreateServices(safeFirst);
        bool?[] modes = [null, safeFirst, null, !safeFirst, null];

        // Act
        var results = modes
            .Select(mode => Inspect(mode, services))
            .ToArray();

        // Assert
        Assert.Equal([(0, 9), (1, 0), (0, 9), (1, 0), (0, 9)], results);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void GetDifferences_CachedContexts_KeepTheirOwnMigrationMode(
        bool safeFirst
    )
    {
        // Arrange
        bool?[] modes = [safeFirst, null, !safeFirst, null, safeFirst];

        // Act
        var results = modes
            .Select(mode => Inspect(mode, null))
            .ToArray();

        // Assert
        Assert.Equal([(1, 0), (0, 9), (1, 0), (0, 9), (1, 0)], results);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void GetDifferences_MissingSafeServices_RejectsGuardedContext(
        bool safeFirst
    )
    {
        // Arrange
        using var services = CreateServices(null);

        // Act
        var error = Assert.Throws<InvalidOperationException>(() => Inspect(safeFirst, services));

        // Assert
        Assert.Contains("requires MySQL SafeMigrations services", error.Message, StringComparison.Ordinal);
    }

    private static (int Typed, int Triggers) Inspect(
        bool? safeFirst,
        IServiceProvider? services
    )
    {
        var builder = Configure(safeFirst);
        if (services is not null)
        {
            builder.UseInternalServiceProvider(services);
        }

        using var context = new GraphMigrationContext(builder.Options, GraphMigrationStage.PreferredJournal);
        var model = context
            .GetService<IDesignTimeModel>()
            .Model
            .GetRelationalModel();

        var operations = context
            .GetService<IMigrationsModelDiffer>()
            .GetDifferences(null, model);

        var typed = 0;
        var triggers = 0;

        foreach (var operation in operations)
        {
            switch (operation)
            {
                case GraphJournalOperation:
                    typed++;
                    break;
                case SqlOperation sql when sql.Sql.Contains("CREATE TRIGGER", StringComparison.Ordinal):
                    triggers++;
                    break;
            }
        }

        return (typed, triggers);
    }

    private static ServiceProvider CreateServices(
        bool? safeFirst
    )
    {
        var services = new ServiceCollection();

        // WHY: Applying the real extensions preserves their decorators and service lifetimes.
        foreach (var extension in Configure(safeFirst)
            .Options.Extensions)
        {
            extension.ApplyServices(services);
        }

        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
    }

    // WHY: Null means ordinary EF, while the two Boolean values select opposite registration orders.
    private static DbContextOptionsBuilder<GraphMigrationContext> Configure(
        bool? safeFirst
    )
    {
        var builder = new DbContextOptionsBuilder<GraphMigrationContext>();
        if (safeFirst is true)
        {
            builder.UseMySqlSafeMigrations();
        }

        builder.UseMySql(
            "Server=localhost;Database=Probe;User ID=probe;Allow User Variables=true",
            MySqlServerVersion.MariaDb(new Version(12, 3, 4)),
            static native => native
                .UseGraphs()
                .UseGraphs());

        if (safeFirst is false)
        {
            builder.UseMySqlSafeMigrations();
        }

        return builder;
    }
}
