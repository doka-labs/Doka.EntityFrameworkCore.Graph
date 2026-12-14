namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Connects the package-selected journal handler without a hard SafeMigrations reference.</summary>
internal static class MySqlGraphJournalAdapter
{
    private static readonly IMySqlGraphJournalOperationFactory? s_handler = Load();

    /// <summary>Exposes the same immutable handler to EF tooling and runtime migration services.</summary>
    internal static void Register(
        DbContextOptionsBuilder builder
    )
    {
        if (s_handler is { } handler)
        {
            ((IDbContextOptionsBuilderInfrastructure)builder).AddOrUpdateExtension(handler);
        }
    }

    /// <summary>Selects the guarded path only for the current context, in either registration order.</summary>
    internal static IMySqlGraphJournalOperationFactory? Resolve(
        IServiceProvider provider
    )
    {
        if (s_handler is null)
        {
            return null;
        }

        var options = provider.GetRequiredService<IDbContextOptions>();

        foreach (var extension in options.Extensions)
        {
            if (extension is IMySqlGraphJournalOperationFactory factory)
            {
                return factory.IsEnabled(options, provider.GetRequiredService<IServiceProviderIsService>())
                    ? factory
                    : null;
            }
        }

        return null;
    }

    private static IMySqlGraphJournalOperationFactory? Load()
    {
        // WHY: Only the optional assembly references SafeMigrations. Resolve one known type once per
        // loaded Graph provider, including a negative result, without scanning application assemblies.
        const string assembly = "Doka.EntityFrameworkCore.Graph.MySql.SafeMigrations";
        var type = Type.GetType(assembly + ".GraphJournalExtension, " + assembly);

        if (type is null)
        {
            return null;
        }

        return Activator.CreateInstance(type) as IMySqlGraphJournalOperationFactory
            ?? throw new InvalidOperationException("The selected Graph journal adapter is incompatible.");
    }
}
