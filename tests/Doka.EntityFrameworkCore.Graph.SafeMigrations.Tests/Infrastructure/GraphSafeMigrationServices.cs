namespace Doka.EntityFrameworkCore.Graph.SafeMigrations.Tests;

/// <summary>Uses the optional packages' actual runtime and EF tooling registration paths.</summary>
internal static class GraphSafeMigrationServices
{
    /// <summary>Enables the actual optional adapter matching the selected native target.</summary>
    internal static void ConfigureOptions(
        DbContextOptionsBuilder options,
        string target
    )
    {
        switch (target)
        {
            case "sqlite":
            case "sqlite-memory":
                options.UseSqliteSafeMigrations();
                break;
            case var postgres when postgres.StartsWith("postgres", StringComparison.Ordinal):
                options.UsePostgreSqlSafeMigrations();
                break;
            case var sqlServer when sqlServer.StartsWith("sqlserver", StringComparison.Ordinal):
                options.UseSqlServerSafeMigrations();
                break;
            case var mySql when mySql.StartsWith("mysql", StringComparison.Ordinal)
                || mySql.StartsWith("mariadb", StringComparison.Ordinal):
                options.UseMySqlSafeMigrations();
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(target), target, "Unknown migration provider target.");
        }
    }

    /// <summary>Discovers the consuming package's real provider-specific tooling extension.</summary>
    internal static void ConfigureDesignServices(
        IServiceCollection services,
        DbContext context
    )
    {
        // WHY: Discover the buildTransitive registration emitted into the consuming assembly, as EF tooling does.
        var registration = typeof(GraphSafeMigrationServices)
            .Assembly
            .GetCustomAttributes<DesignTimeServicesReferenceAttribute>()
            .Single(attribute => attribute.ForProvider == context.Database.ProviderName);

        var type = Type.GetType(registration.TypeName, throwOnError: true)!;
        var designServices = (IDesignTimeServices)Activator.CreateInstance(type)!;
        designServices.ConfigureDesignTimeServices(services);
    }

    /// <summary>Replays compiled operations past the migration-history short circuit.</summary>
    internal static async Task ExecuteAsync(
        DbContext context,
        IReadOnlyList<MigrationOperation> operations,
        CancellationToken cancellationToken
    )
    {
        var commands = context
            .GetService<IMigrationsSqlGenerator>()
            .Generate(operations, context.Model);

        var connection = context.GetService<IRelationalConnection>();

        // WHY: Execute generated commands in provider order without enumerating an unbounded source.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < commands.Count; index++)
        {
            await commands[index]
                .ExecuteNonQueryAsync(connection, cancellationToken: cancellationToken);
        }
    }

    /// <summary>Introduces incompatible physical drift without passing through migration guards.</summary>
    internal static async Task ReplaceIndexAsync(
        DbContext context,
        ExpectedIndexDefinition definition,
        string wrongColumn,
        CancellationToken cancellationToken
    )
    {
        var sql = context.GetService<ISqlGenerationHelper>();
        var index = sql.DelimitIdentifier(definition.Name);
        var table = sql.DelimitIdentifier(definition.Table, definition.Schema);
        var drop = context.Database.ProviderName switch
        {
            "Microsoft.EntityFrameworkCore.Sqlite" => $"DROP INDEX {index}",
            "Npgsql.EntityFrameworkCore.PostgreSQL" =>
                $"DROP INDEX {sql.DelimitIdentifier(definition.Name, definition.Schema)}",
            "Doka.EntityFrameworkCore.MySql" or "Microsoft.EntityFrameworkCore.SqlServer" =>
                $"DROP INDEX {index} ON {table}",
            _ => throw new InvalidOperationException("Unknown physical index provider."),
        };

        // WHY: Only provider-delimited identifiers are interpolated; deliberately incompatible DDL models Host drift.
        await context.Database.ExecuteSqlRawAsync(drop, cancellationToken);
        await CreateConflictingIndexAsync(context, definition, wrongColumn, cancellationToken);
    }

    /// <summary>Introduces a conflicting pending index without running its generated guard.</summary>
    internal static async Task CreateConflictingIndexAsync(
        DbContext context,
        ExpectedIndexDefinition definition,
        string wrongColumn,
        CancellationToken cancellationToken
    )
    {
        var sql = context.GetService<ISqlGenerationHelper>();
        var index = sql.DelimitIdentifier(definition.Name);
        var table = sql.DelimitIdentifier(definition.Table, definition.Schema);
        var column = sql.DelimitIdentifier(wrongColumn);

        // WHY: Provider-delimited metadata identifiers intentionally create incompatible external DDL.
        var create = $"CREATE INDEX {index} ON {table} ({column})";
        await context.Database.ExecuteSqlRawAsync(create, cancellationToken);
    }
}
