using Doka.EntityFrameworkCore.Graph.Sqlite;

namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Registers graph integration on the native Sqlite provider builder.</summary>
public static class SqliteGraphOptionsBuilderExtensions
{
    /// <summary>Registers graph integration idempotently while preserving previous Host graph settings.</summary>
    /// <param name="optionsBuilder">The existing native provider options builder.</param>
    /// <returns>The same native provider builder.</returns>
    /// <exception cref="ArgumentNullException">The native builder is null.</exception>
    /// <exception cref="InvalidOperationException">A conflicting graph provider is already registered.</exception>
    public static SqliteDbContextOptionsBuilder UseGraphs(
        this SqliteDbContextOptionsBuilder optionsBuilder
    )
        => Register(optionsBuilder, null);

    /// <summary>Overlays explicit query defaults and hard Host limits on the native graph registration.</summary>
    /// <param name="optionsBuilder">The existing native provider options builder.</param>
    /// <param name="configure">The graph Host settings applied atomically when the callback succeeds.</param>
    /// <returns>The same native provider builder.</returns>
    /// <exception cref="ArgumentNullException">The native builder or callback is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A supplied budget is negative.</exception>
    /// <exception cref="InvalidOperationException">A conflicting graph provider is already registered.</exception>
    public static SqliteDbContextOptionsBuilder UseGraphs(
        this SqliteDbContextOptionsBuilder optionsBuilder,
        Action<GraphOptionsBuilder> configure
    )
    {
        ArgumentNullException.ThrowIfNull(configure);

        return Register(optionsBuilder, configure);
    }

    private static SqliteDbContextOptionsBuilder Register(
        SqliteDbContextOptionsBuilder optionsBuilder,
        Action<GraphOptionsBuilder>? configure
    )
    {
        ArgumentNullException.ThrowIfNull(optionsBuilder);
        var core = ((IRelationalDbContextOptionsBuilderInfrastructure)optionsBuilder).OptionsBuilder;
        GraphProviderRegistration.Register(
            core,
            typeof(SqliteGraphModelPolicy),
            typeof(SqliteGraphQueryExecutor),
            typeof(SqliteGraphWorksetModelPolicy),
            typeof(SqliteGraphReferenceProvider),
            typeof(SqliteGraphMutationExecutor),
            typeof(SqliteGraphHostProofRegistration),
            configure);

        return optionsBuilder;
    }
}
