namespace Doka.Graph.Providers.Tests;

/// <summary>The registration examples of the PostgreSQL, SQLite and SQL Server package READMEs.</summary>
public static class PackageReadmeExamples
{
    /// <summary>Registers Graph on the PostgreSQL provider.</summary>
    /// <param name="connectionString">The connection string of the Host database.</param>
    /// <returns>The context options with Graph registered.</returns>
    public static DbContextOptions<FamilyTreeContext> PostgreSql(
        string connectionString
    )
    {
        var options = new DbContextOptionsBuilder<FamilyTreeContext>()
            .UseNpgsql(connectionString, provider => provider.UseGraphs())
            .Options;

        return options;
    }

    /// <summary>Registers Graph on the SQLite provider.</summary>
    /// <param name="connectionString">The connection string of the Host database.</param>
    /// <returns>The context options with Graph registered.</returns>
    public static DbContextOptions<FamilyTreeContext> Sqlite(
        string connectionString
    )
    {
        var options = new DbContextOptionsBuilder<FamilyTreeContext>()
            .UseSqlite(connectionString, provider => provider.UseGraphs())
            .Options;

        return options;
    }

    /// <summary>Registers Graph on the SQL Server provider.</summary>
    /// <param name="connectionString">The connection string of the Host database.</param>
    /// <returns>The context options with Graph registered.</returns>
    public static DbContextOptions<FamilyTreeContext> SqlServer(
        string connectionString
    )
    {
        var options = new DbContextOptionsBuilder<FamilyTreeContext>()
            .UseSqlServer(connectionString, provider => provider.UseGraphs())
            .Options;

        return options;
    }
}
