namespace Doka.Graph.Providers.Tests;

/// <summary>Waits until a started SQL Server accepts the administrator login and answers a query.</summary>
internal sealed class SqlServerLoginWait : IWaitUntil
{
    private readonly string _password;

    internal SqlServerLoginWait(
        string password
    )
    {
        _password = password;
    }

    /// <inheritdoc />
    public Task<bool> UntilAsync(
        IContainer container
    ) => AcceptsLoginAsync(
        Administration(container, _password),
        CancellationToken.None);

    /// <summary>Returns the administrator connection string of the started server.</summary>
    internal static string Administration(
        IContainer container,
        string password
    ) => new SqlConnectionStringBuilder
    {
        DataSource = container.Hostname + "," + container.GetMappedPublicPort(1433),
        InitialCatalog = "master",
        UserID = "sa",
        Password = password,
        TrustServerCertificate = true,
        Pooling = false,
        MultipleActiveResultSets = false,
        CommandTimeout = GraphTestExecutionPolicy.CommandTimeoutSeconds,
        ConnectTimeout = 0,
    }.ConnectionString;

    /// <summary>Returns whether the server accepts the login and answers a query.</summary>
    internal static async Task<bool> AcceptsLoginAsync(
        string administration,
        CancellationToken cancellationToken
    )
    {
        // WHY: SQL Server logs "SQL Server is now ready for client connections" before it has finished upgrading
        // its system databases; until "Recovery is complete" follows, the administrator login fails with "Login
        // failed for user 'sa'" (reason in the server log: "An error occurred while evaluating the password").
        // Release candidate run 47203429231 failed three cases of SQL Server 2025 this way, and continuous login
        // attempts against the 2025-CU11 image reproduce it between the two log lines. Only a login that
        // succeeds proves readiness, which is how the Testcontainers SQL Server module waits: it runs
        // sqlcmd -Q "SELECT 1;" until that exits with 0.
        // https://github.com/testcontainers/testcontainers-dotnet/blob/4.17.0/src/Testcontainers.MsSql/MsSqlBuilder.cs
        await using var connection = new SqlConnection(administration);

        try
        {
            await connection.OpenAsync(cancellationToken);
            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT 1";
            await command.ExecuteScalarAsync(cancellationToken);

            return true;
        }
        catch (SqlException)
        {
            return false;
        }
    }
}
