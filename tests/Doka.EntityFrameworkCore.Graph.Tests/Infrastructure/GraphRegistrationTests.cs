namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphRegistrationTests
{
    public static TheoryData<string> Providers =>
    [
        "mysql",
        "postgres",
        "sqlite",
        "sqlserver",
    ];

    private static DbContextOptions<MappingContext> Options(
        string provider,
        bool useGraphs
    )
    {
        var builder = new DbContextOptionsBuilder<MappingContext>();

        switch (provider)
        {
            case "sqlserver":
                builder.UseSqlServer(
                    "Server=127.0.0.1;Database=GraphRegistration;User Id=offline;Password=offline;Encrypt=false",
                    native =>
                    {
                        if (useGraphs)
                        {
                            native.UseGraphs();
                        }
                    });

                break;
            case "postgres":
                builder.UseNpgsql(
                    "Host=127.0.0.1;Database=GraphRegistration",
                    native =>
                    {
                        if (useGraphs)
                        {
                            native.UseGraphs();
                        }
                    });

                break;
            case "sqlite":
                builder.UseSqlite(
                    "Data Source=:memory:",
                    native =>
                    {
                        if (useGraphs)
                        {
                            native.UseGraphs();
                        }
                    });

                break;
            default:
                builder.UseMySql(
                    "Server=127.0.0.1;Database=GraphRegistration;UserID=offline;",
                    MySqlServerVersion.MariaDb(new Version(12, 3, 3)),
                    native =>
                    {
                        if (useGraphs)
                        {
                            native.UseGraphs();
                        }
                    });

                break;
        }

        return builder.Options;
    }
}
