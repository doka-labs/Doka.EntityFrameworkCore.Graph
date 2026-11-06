using Doka.EntityFrameworkCore.Graph.SqlServer;

namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Registers graph integration on the native SqlServer provider builder.</summary>
public static class SqlServerGraphOptionsBuilderExtensions
{
    /// <summary>Registers graph integration idempotently while preserving previous Host graph settings.</summary>
    /// <param name="optionsBuilder">The existing native provider options builder.</param>
    /// <returns>The same native provider builder.</returns>
    /// <exception cref="ArgumentNullException">The native builder is null.</exception>
    /// <exception cref="InvalidOperationException">A conflicting graph provider is already registered.</exception>
    public static SqlServerDbContextOptionsBuilder UseGraphs(
        this SqlServerDbContextOptionsBuilder optionsBuilder
    )
        => Register(optionsBuilder, null);

    /// <summary>Overlays explicit query defaults and hard Host limits on the native graph registration.</summary>
    /// <param name="optionsBuilder">The existing native provider options builder.</param>
    /// <param name="configure">The graph Host settings applied atomically when the callback succeeds.</param>
    /// <returns>The same native provider builder.</returns>
    /// <exception cref="ArgumentNullException">The native builder or callback is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A supplied budget is negative.</exception>
    /// <exception cref="InvalidOperationException">A conflicting graph provider is already registered.</exception>
    public static SqlServerDbContextOptionsBuilder UseGraphs(
        this SqlServerDbContextOptionsBuilder optionsBuilder,
        Action<GraphOptionsBuilder> configure
    )
    {
        ArgumentNullException.ThrowIfNull(configure);

        return Register(optionsBuilder, configure);
    }

    private static SqlServerDbContextOptionsBuilder Register(
        SqlServerDbContextOptionsBuilder optionsBuilder,
        Action<GraphOptionsBuilder>? configure
    )
    {
        ArgumentNullException.ThrowIfNull(optionsBuilder);
        var core = ((IRelationalDbContextOptionsBuilderInfrastructure)optionsBuilder).OptionsBuilder;
        GraphProviderRegistration.Register(
            core,
            typeof(SqlServerGraphModelPolicy),
            typeof(SqlServerGraphQueryExecutor),
            typeof(SqlServerGraphWorksetModelPolicy),
            typeof(SqlServerGraphReferenceProvider),
            typeof(SqlServerGraphMutationExecutor),
            typeof(SqlServerGraphHostProofRegistration),
            configure);

        return optionsBuilder;
    }
}
