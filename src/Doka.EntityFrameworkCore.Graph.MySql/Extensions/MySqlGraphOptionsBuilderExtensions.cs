using Doka.EntityFrameworkCore.Graph.MySql;

namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Registers graph model integration inside the native Doka MySQL and MariaDB options callback.</summary>
public static class MySqlGraphOptionsBuilderExtensions
{
    /// <summary>Registers graph integration idempotently while preserving earlier graph host settings.</summary>
    /// <param name="optionsBuilder">The existing native Doka provider builder.</param>
    /// <returns>The same native provider builder.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="optionsBuilder" /> is null.</exception>
    /// <exception cref="InvalidOperationException">Another graph provider policy has already been selected.</exception>
    public static MySqlDbContextOptionsBuilder UseGraphs(
        this MySqlDbContextOptionsBuilder optionsBuilder
    ) => Register(optionsBuilder, null);

    /// <summary>Overlays explicit query defaults and hard limits on the existing graph registration.</summary>
    /// <param name="optionsBuilder">The existing native Doka provider builder.</param>
    /// <param name="configure">The graph host settings applied atomically when this callback succeeds.</param>
    /// <returns>The same native provider builder.</returns>
    /// <remarks>Omitted dimensions and parameterless registration preserve prior settings.</remarks>
    /// <exception cref="ArgumentNullException">The provider builder or callback is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A supplied budget is negative.</exception>
    /// <exception cref="InvalidOperationException">Another graph provider policy has already been selected.</exception>
    public static MySqlDbContextOptionsBuilder UseGraphs(
        this MySqlDbContextOptionsBuilder optionsBuilder,
        Action<GraphOptionsBuilder> configure
    )
    {
        ArgumentNullException.ThrowIfNull(configure);

        return Register(optionsBuilder, configure);
    }

    /// <summary>Publishes immutable graph settings through the native builder's public EF seam.</summary>
    private static MySqlDbContextOptionsBuilder Register(
        MySqlDbContextOptionsBuilder optionsBuilder,
        Action<GraphOptionsBuilder>? configure
    )
    {
        ArgumentNullException.ThrowIfNull(optionsBuilder);
        var core = ((IRelationalDbContextOptionsBuilderInfrastructure)optionsBuilder).OptionsBuilder;
        GraphProviderRegistration.Register(
            core,
            typeof(MySqlGraphModelPolicy),
            typeof(MySqlGraphQueryExecutor),
            typeof(MySqlGraphWorksetModelPolicy),
            typeof(MySqlGraphReferenceProvider),
            typeof(MySqlGraphMutationExecutor),
            typeof(MySqlGraphHostProofRegistration),
            configure);

        MySqlGraphHostProofTransactionObserver.Configure(core);

        return optionsBuilder;
    }
}
