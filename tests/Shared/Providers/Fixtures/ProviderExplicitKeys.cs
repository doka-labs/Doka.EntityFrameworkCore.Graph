namespace Doka.Graph.Providers.Tests;

/// <summary>Saves Host rows that carry explicit values for a store-generated single-column key.</summary>

// WHY: Graph's own edge creation needs the generated key, while fixtures seed rows with fixed keys. SQL Server rejects
// explicit IDENTITY values unless IDENTITY_INSERT is ON for that table, and EF Core does not set it. A larger
// inserted value advances the identity, so keys that Graph generates later do not collide with the fixed ones.
// https://learn.microsoft.com/ef/core/modeling/generated-properties
// https://learn.microsoft.com/sql/t-sql/statements/set-identity-insert-transact-sql
internal static class ProviderExplicitKeys
{
    /// <summary>Runs the save with IDENTITY_INSERT for the entity's table where SQL Server requires it.</summary>
    internal static async Task SaveAsync<TEntity>(
        DbContext host,
        [InstantHandle(RequireAwait = true)] Func<Task> save,
        CancellationToken cancellationToken
    )
        where TEntity : class
    {
        var table = IdentityTable(host, typeof(TEntity));

        if (table is null)
        {
            await save();

            return;
        }

        var enable = "SET IDENTITY_INSERT " + table + " ON";
        var disable = "SET IDENTITY_INSERT " + table + " OFF";
        await host.Database.OpenConnectionAsync(cancellationToken);

        try
        {
            await host.Database.ExecuteSqlRawAsync(enable, cancellationToken);
            try
            {
                await save();
            }
            catch
            {
                await host.Database.ExecuteSqlRawAsync(disable, CancellationToken.None);

                throw;
            }

            await host.Database.ExecuteSqlRawAsync(disable, cancellationToken);
        }
        finally
        {
            await host.Database.CloseConnectionAsync();
        }
    }

    private static string? IdentityTable(
        DbContext host,
        Type entityType
    )
    {
        if (!host.Database.IsSqlServer())
        {
            return null;
        }

        var entity = host.Model.FindEntityType(entityType)
            ?? throw new InvalidOperationException("The explicit-key entity is not mapped by the Host model.");

        if (entity.FindPrimaryKey()
                ?.Properties is not [var key]
            || SqlServerPropertyExtensions.GetValueGenerationStrategy(key) is not SqlServerValueGenerationStrategy
                .IdentityColumn)
        {
            return null;
        }

        return host
            .GetService<ISqlGenerationHelper>()
            .DelimitIdentifier(
                entity.GetTableName() ?? throw new InvalidOperationException("The explicit-key entity has no table."),
                entity.GetSchema());
    }
}
