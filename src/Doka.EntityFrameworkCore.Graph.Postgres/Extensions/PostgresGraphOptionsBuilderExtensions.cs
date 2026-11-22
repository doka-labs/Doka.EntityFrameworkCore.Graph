namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Registers graph integration on the native Postgres provider builder.</summary>
[PublicAPI]
public static class PostgresGraphOptionsBuilderExtensions
{
    /// <summary>Provides graph registration on the existing native provider builder.</summary>
    /// <param name="optionsBuilder">The existing native provider builder.</param>
    extension(
        NpgsqlDbContextOptionsBuilder optionsBuilder
    )
    {
        /// <summary>Registers graph integration idempotently while preserving previous Host graph settings.</summary>
        /// <returns>The same native provider builder.</returns>
        /// <exception cref="ArgumentNullException">The native builder is null.</exception>
        /// <exception cref="InvalidOperationException">A conflicting graph provider is already registered.</exception>
        public NpgsqlDbContextOptionsBuilder UseGraphs() => Register(optionsBuilder, null);

        /// <summary>Overlays explicit query defaults and hard Host limits on the native graph registration.</summary>
        /// <param name="configure">The graph Host settings applied atomically when the callback succeeds.</param>
        /// <returns>The same native provider builder.</returns>
        /// <exception cref="ArgumentNullException">The native builder or callback is null.</exception>
        /// <exception cref="ArgumentOutOfRangeException">A supplied budget is negative.</exception>
        /// <exception cref="InvalidOperationException">A conflicting graph provider is already registered.</exception>
        public NpgsqlDbContextOptionsBuilder UseGraphs(
            Action<GraphOptionsBuilder> configure
        )
        {
            ArgumentNullException.ThrowIfNull(configure);

            return Register(optionsBuilder, configure);
        }
    }

    private static NpgsqlDbContextOptionsBuilder Register(
        NpgsqlDbContextOptionsBuilder optionsBuilder,
        Action<GraphOptionsBuilder>? configure
    )
    {
        ArgumentNullException.ThrowIfNull(optionsBuilder);
        var core = ((IRelationalDbContextOptionsBuilderInfrastructure)optionsBuilder).OptionsBuilder;
        GraphProviderRegistration.Register(
            core,
            typeof(PostgresGraphModelPolicy),
            typeof(PostgresGraphQueryExecutor),
            typeof(PostgresGraphWorksetModelPolicy),
            typeof(PostgresGraphReferenceProvider),
            typeof(PostgresGraphMutationExecutor),
            typeof(PostgresGraphHostProofRegistration),
            configure);

        return optionsBuilder;
    }
}
